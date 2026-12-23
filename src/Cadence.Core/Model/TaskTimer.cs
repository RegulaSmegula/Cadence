using System.Globalization;
using Cadence.Core.Ipc;

namespace Cadence.Core.Model;

/// <summary>What the Tray has to do for a running timer (<see cref="TaskTimer.Next"/>).</summary>
public enum TimerStep { None, Remind, TimeOut }

/// <summary>
/// The timer and the session log. One timer at a time, in <see cref="DataPayload.Timer"/>;
/// nothing counts, elapsed is now − StartedAt. Whoever is the data writer (App or Tray) applies these.
/// </summary>
public static class TaskTimer
{
    /// <summary>Starts timing a task; a timer on another task stops first. Backlog and To Do become In Progress.</summary>
    public static void Start(DataPayload data, TaskItem task, Guid machineId, string machineName, DateTimeOffset now)
    {
        if (task.Kind != TaskKind.Project) throw new InvalidOperationException("only project tasks have time tracking");
        if (data.Timer?.TaskId == task.Id) return;
        Stop(data, now, SessionEndReason.SwitchedTask);
        data.Timer = new ActiveTimer { TaskId = task.Id, StartedAt = now, LastConfirmedAt = now, MachineId = machineId, MachineName = machineName };
        if (task.Status is TaskItemStatus.Backlog or TaskItemStatus.ToDo) ProjectList.SetStatus(data, task, TaskItemStatus.InProgress, now);
        task.UpdatedAt = now;
    }

    /// <summary>Ends the running timer, if any, and logs the session. An end the user didn't choose is flagged for review.</summary>
    public static void Stop(DataPayload data, DateTimeOffset at, SessionEndReason reason)
    {
        if (data.Timer is not { } timer) return;
        data.Timer = null;
        if (data.Tasks.Find(t => t.Id == timer.TaskId) is not { } task) return;
        task.Sessions.Add(new TimeSession
        {
            Start = timer.StartedAt,
            End = at > timer.StartedAt ? at : timer.StartedAt,
            EndReason = reason,
            NeedsReview = reason is SessionEndReason.ReminderTimeout or SessionEndReason.Recovered,
        });
        task.UpdatedAt = at;
    }

    /// <summary>
    /// Applies a command from the Tray. False (nothing changed) when it's about a timer that isn't running any more, so
    /// a command that arrives late or twice does no harm.
    /// </summary>
    public static bool Apply(DataPayload data, TimerCommand command, Guid machineId, string machineName)
    {
        if (command.Kind == TimerCommandKind.Start)
        {
            if (data.Timer?.TaskId == command.TaskId || data.Tasks.Find(t => t.Id == command.TaskId && t.Kind == TaskKind.Project) is not { } task) return false;
            Start(data, task, machineId, machineName, command.At);
            return true;
        }
        if (data.Timer is not { } timer || timer.TaskId != command.TaskId || timer.StartedAt != command.StartedAt) return false;
        switch (command.Kind)
        {
            case TimerCommandKind.Stop:
                Stop(data, command.At, command.Reason);
                break;
            case TimerCommandKind.Confirm:
                timer.LastConfirmedAt = command.At;
                timer.ReminderSentAt = null;
                break;
            case TimerCommandKind.Remind:
                timer.ReminderSentAt = command.At;
                break;
        }
        return true;
    }

    // ---------------------------------------------------------------- reminders (on the machine that owns the timer)

    /// <summary>When the next reminder or, after one, the auto-stop is due. With reminders off (interval 0): never.</summary>
    public static DateTimeOffset NextDue(TimerState timer) =>
        timer.IntervalMinutes <= 0 ? DateTimeOffset.MaxValue
        : timer.ReminderSentAt is { } sent ? sent + TimeSpan.FromMinutes(Math.Max(1, timer.TimeoutMinutes))
        : timer.LastConfirmedAt + TimeSpan.FromMinutes(timer.IntervalMinutes);

    /// <summary>
    /// Changes the reminder interval; 0 is never. For a timer of this PC it counts as "yes, still working": an open
    /// reminder goes away, and the new interval starts now instead of being overdue at once.
    /// </summary>
    public static void SetInterval(DataPayload data, int minutes, DateTimeOffset now, Guid machineId)
    {
        data.Settings.ReminderIntervalMinutes = minutes;
        if (data.Timer is not { } timer || timer.MachineId != machineId) return;
        timer.LastConfirmedAt = now;
        timer.ReminderSentAt = null;
    }

    public static TimerStep Next(TimerState timer, DateTimeOffset now) =>
        timer.TaskId is null || now < NextDue(timer) ? TimerStep.None
        : timer.ReminderSentAt is null ? TimerStep.Remind : TimerStep.TimeOut;

    /// <summary>
    /// The end of a timer that was left running by a crash or a power cut: the last sign of life, which can be the
    /// timer's own start or confirmation when those are newer than the heartbeat.
    /// </summary>
    public static DateTimeOffset RecoveredEnd(TimerState timer, DateTimeOffset? lastAliveAt) =>
        lastAliveAt > timer.LastConfirmedAt ? lastAliveAt.Value : timer.LastConfirmedAt;

    /// <summary>The task of the latest session that isn't done: what "Resume" in the tray menu continues.</summary>
    public static TaskItem? LastTimed(DataPayload data) => data.Tasks
        .Where(t => t.Kind == TaskKind.Project && t.Status != TaskItemStatus.Done && t.Sessions.Count > 0)
        .MaxBy(t => t.Sessions.Max(s => s.End));

    // ---------------------------------------------------------------- session log

    /// <summary>The latest session with an end the user didn't choose and hasn't looked at.</summary>
    public static (TaskItem Task, TimeSession Session)? NeedsReview(DataPayload data) => data.Tasks
        .SelectMany(t => t.Sessions.Where(s => s.NeedsReview).Select(s => ((TaskItem, TimeSession)?)(t, s)))
        .MaxBy(x => x!.Value.Item2.End);

    /// <summary>Adds a session by hand, or changes one. The end must be after the start.</summary>
    public static void SetSession(TaskItem task, TimeSession? session, DateTimeOffset start, DateTimeOffset end, DateTimeOffset now)
    {
        if (task.Kind != TaskKind.Project) throw new InvalidOperationException("only project tasks have time tracking");
        if (end <= start) throw new InvalidOperationException("a session ends after it starts");
        if (session is null) task.Sessions.Add(session = new TimeSession { EndReason = SessionEndReason.Manual });
        session.Start = start;
        session.End = end;
        session.NeedsReview = false;
        task.UpdatedAt = now;
    }

    /// <summary>
    /// The instants for a session edited as a day and two times (minutes only). An end before the start is on the next
    /// day; null when they are equal. A time that wasn't changed keeps its seconds.
    /// </summary>
    public static (DateTimeOffset Start, DateTimeOffset End)? ResolveTimes(TimeSession? original, DateOnly day, TimeOnly start, TimeOnly end, TimeZoneInfo zone)
    {
        var from = At(day, start);
        var to = At(end < start ? day.AddDays(1) : day, end);
        if (original is not null)
        {
            if (SameMinute(original.Start, from)) from = original.Start;
            if (SameMinute(original.End, to)) to = original.End;
        }
        return to > from ? (from, to) : null;

        DateTimeOffset At(DateOnly d, TimeOnly t)
        {
            var local = d.ToDateTime(t);
            return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
        }

        static bool SameMinute(DateTimeOffset a, DateTimeOffset b) => a.UtcTicks / TimeSpan.TicksPerMinute == b.UtcTicks / TimeSpan.TicksPerMinute;
    }

    // ---------------------------------------------------------------- texts

    /// <summary><c>1h 23m</c>, <c>12m</c>; whole minutes, rounded down.</summary>
    public static string Format(TimeSpan time)
    {
        var minutes = Math.Max(0, (long)time.TotalMinutes);
        return minutes < 60 ? $"{minutes}m" : $"{minutes / 60}h {minutes % 60}m";
    }

    /// <summary>A time of day as typed: <c>9:30</c>, <c>14.05</c>, <c>1405</c>, <c>930</c>, <c>14</c>. Null when it isn't one.</summary>
    public static TimeOnly? ParseTime(string text)
    {
        text = text.Trim();
        var split = text.IndexOfAny([':', '.']);
        var (hours, minutes) = split >= 0 ? (text[..split], text[(split + 1)..]) : text.Length > 2 ? (text[..^2], text[^2..]) : (text, "00");
        return minutes.Length == 2
            && int.TryParse(hours, NumberStyles.None, CultureInfo.InvariantCulture, out var h) && h < 24
            && int.TryParse(minutes, NumberStyles.None, CultureInfo.InvariantCulture, out var m) && m < 60
            ? new TimeOnly(h, m) : null;
    }
}
