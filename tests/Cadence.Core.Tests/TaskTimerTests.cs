using Cadence.Core.Ipc;
using Cadence.Core.Model;

namespace Cadence.Core.Tests;

public class TaskTimerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Pc = Guid.NewGuid();

    private static (DataPayload Data, TaskItem A, TaskItem B) Sample()
    {
        var data = new DataPayload();
        var project = new Project { Name = "Lighthouse" };
        ProjectList.Add(data, project);
        return (data, ProjectList.AddTask(data, project, null, "a", T0)!, ProjectList.AddTask(data, project, null, "b", T0)!);
    }

    private static void Start(DataPayload data, TaskItem task, DateTimeOffset at) => TaskTimer.Start(data, task, Pc, "DESKTOP", at);

    private static TimerCommand Command(DataPayload data, TimerCommandKind kind, DateTimeOffset at, SessionEndReason reason = SessionEndReason.Manual) =>
        new(kind, data.Timer!.TaskId, data.Timer.StartedAt, at, reason);

    [Fact]
    public void Starting_moves_the_task_to_in_progress_and_stops_the_other_timer()
    {
        var (data, a, b) = Sample();
        Start(data, a, T0);
        Assert.Equal(TaskItemStatus.InProgress, a.Status);
        Assert.Equal("DESKTOP", data.Timer!.MachineName);
        Start(data, a, T0.AddMinutes(5)); // already running: goes on
        Assert.Equal(T0, data.Timer.StartedAt);

        b.Status = TaskItemStatus.Review;
        Start(data, b, T0.AddMinutes(30));
        Assert.Equal(b.Id, data.Timer.TaskId);
        Assert.Equal(TaskItemStatus.Review, b.Status);
        var session = Assert.Single(a.Sessions);
        Assert.Equal((T0, T0.AddMinutes(30), SessionEndReason.SwitchedTask, false), (session.Start, session.End, session.EndReason, session.NeedsReview));
        Assert.Equal(0.5, ProjectList.SpentHours(a));
        Assert.Empty(DataRules.Validate(data));

        var quick = QuickList.Add(data, new DateOnly(2026, 12, 23), null, "quick", T0)!;
        Assert.Throws<InvalidOperationException>(() => Start(data, quick, T0));
    }

    [Theory]
    [InlineData(SessionEndReason.Manual, false)]
    [InlineData(SessionEndReason.ReminderNo, false)]
    [InlineData(SessionEndReason.Suspend, false)]
    [InlineData(SessionEndReason.Shutdown, false)]
    [InlineData(SessionEndReason.ReminderTimeout, true)]
    [InlineData(SessionEndReason.Recovered, true)]
    public void Only_an_end_the_user_did_not_choose_needs_review(SessionEndReason reason, bool review)
    {
        var (data, a, _) = Sample();
        Start(data, a, T0);
        TaskTimer.Stop(data, T0.AddHours(1), reason);
        Assert.Null(data.Timer);
        Assert.Equal(review, a.Sessions[0].NeedsReview);
        Assert.Equal(review ? a.Sessions[0] : null, TaskTimer.NeedsReview(data)?.Session);
        TaskTimer.Stop(data, T0.AddHours(2), reason); // nothing runs
        Assert.Single(a.Sessions);
    }

    [Fact]
    public void Finishing_a_task_stops_its_timer_only()
    {
        var (data, a, b) = Sample();
        Start(data, a, T0);
        ProjectList.SetStatus(data, b, TaskItemStatus.Done, T0.AddMinutes(1));
        Assert.NotNull(data.Timer);
        ProjectList.SetStatus(data, a, TaskItemStatus.Done, T0.AddMinutes(15));
        Assert.Null(data.Timer);
        Assert.Equal(0.25, ProjectList.SpentHours(a));
    }

    [Fact]
    public void Commands_for_another_timer_are_ignored()
    {
        var (data, a, b) = Sample();
        Assert.True(TaskTimer.Apply(data, new TimerCommand(TimerCommandKind.Start, a.Id, default, T0), Pc, "DESKTOP"));
        var stop = Command(data, TimerCommandKind.Stop, T0.AddMinutes(10));
        Assert.False(TaskTimer.Apply(data, stop with { TaskId = b.Id }, Pc, ""));
        Assert.False(TaskTimer.Apply(data, stop with { StartedAt = T0.AddTicks(1) }, Pc, ""));
        Assert.True(TaskTimer.Apply(data, stop, Pc, ""));
        Assert.False(TaskTimer.Apply(data, stop, Pc, "")); // sent twice
        Assert.Single(a.Sessions);
        Assert.False(TaskTimer.Apply(data, new TimerCommand(TimerCommandKind.Start, Guid.NewGuid(), default, T0), Pc, ""));
    }

    [Fact]
    public void Reminder_yes_restarts_the_hour_and_no_answer_stops_at_the_reminder()
    {
        var (data, a, _) = Sample();
        Start(data, a, T0);
        Assert.Equal(TimerStep.None, TaskTimer.Next(TimerState.From(data), T0.AddMinutes(59)));
        Assert.Equal(TimerStep.Remind, TaskTimer.Next(TimerState.From(data), T0.AddMinutes(60)));

        TaskTimer.Apply(data, Command(data, TimerCommandKind.Remind, T0.AddMinutes(60)), Pc, "");
        Assert.Equal(TimerStep.None, TaskTimer.Next(TimerState.From(data), T0.AddMinutes(74)));
        TaskTimer.Apply(data, Command(data, TimerCommandKind.Confirm, T0.AddMinutes(70)), Pc, "");
        Assert.Equal(TimerStep.None, TaskTimer.Next(TimerState.From(data), T0.AddMinutes(129)));
        Assert.Equal(TimerStep.Remind, TaskTimer.Next(TimerState.From(data), T0.AddMinutes(130)));

        TaskTimer.Apply(data, Command(data, TimerCommandKind.Remind, T0.AddMinutes(130)), Pc, "");
        Assert.Equal(TimerStep.TimeOut, TaskTimer.Next(TimerState.From(data), T0.AddMinutes(145)));
        var sent = TimerState.From(data).ReminderSentAt!.Value;
        TaskTimer.Apply(data, Command(data, TimerCommandKind.Stop, sent, SessionEndReason.ReminderTimeout), Pc, "");
        Assert.Equal(T0.AddMinutes(130), a.Sessions[0].End);
        Assert.Equal(TimerStep.None, TaskTimer.Next(TimerState.From(data), T0.AddDays(1)));
    }

    [Fact]
    public void The_intervals_come_from_the_settings()
    {
        var (data, a, _) = Sample();
        data.Settings.ReminderIntervalMinutes = 30;
        data.Settings.ReminderTimeoutMinutes = 5;
        Start(data, a, T0);
        Assert.Equal(T0.AddMinutes(30), TaskTimer.NextDue(TimerState.From(data)));
        data.Timer!.ReminderSentAt = T0.AddMinutes(30);
        Assert.Equal(T0.AddMinutes(35), TaskTimer.NextDue(TimerState.From(data)));
    }

    [Fact]
    public void Never_means_no_reminder_and_no_auto_stop()
    {
        var (data, a, _) = Sample();
        Start(data, a, T0);
        data.Timer!.ReminderSentAt = T0.AddMinutes(60); // still open, e.g. of a timer on the other PC
        data.Settings.ReminderIntervalMinutes = 0;
        Assert.Equal(TimerStep.None, TaskTimer.Next(TimerState.From(data), T0.AddDays(3)));
    }

    [Fact]
    public void Changing_the_interval_confirms_the_timer_of_this_pc_only()
    {
        var (data, a, _) = Sample();
        Start(data, a, T0);
        data.Timer!.ReminderSentAt = T0.AddMinutes(60);

        TaskTimer.SetInterval(data, 15, T0.AddMinutes(65), Guid.NewGuid());
        Assert.Equal(T0, data.Timer.LastConfirmedAt);
        Assert.NotNull(data.Timer.ReminderSentAt);

        TaskTimer.SetInterval(data, 15, T0.AddMinutes(65), data.Timer.MachineId);
        Assert.Null(data.Timer.ReminderSentAt);
        Assert.Equal(T0.AddMinutes(80), TaskTimer.NextDue(TimerState.From(data)));
    }

    [Fact]
    public void A_crash_ends_the_timer_at_the_last_sign_of_life()
    {
        var (data, a, _) = Sample();
        Start(data, a, T0);
        var state = TimerState.From(data);
        Assert.Equal(T0.AddMinutes(25), TaskTimer.RecoveredEnd(state, T0.AddMinutes(25)));
        Assert.Equal(T0, TaskTimer.RecoveredEnd(state, T0.AddMinutes(-3))); // the heartbeat is from before the start
        Assert.Equal(T0, TaskTimer.RecoveredEnd(state, null));
        TaskTimer.Stop(data, T0.AddMinutes(-3), SessionEndReason.Recovered);
        Assert.Equal(a.Sessions[0].Start, a.Sessions[0].End); // never negative
    }

    [Fact]
    public void Resume_offers_the_last_timed_task_that_is_not_done()
    {
        var (data, a, b) = Sample();
        Assert.Null(TaskTimer.LastTimed(data));
        Start(data, a, T0);
        Start(data, b, T0.AddMinutes(10));
        TaskTimer.Stop(data, T0.AddMinutes(20), SessionEndReason.Manual);
        Assert.Equal(b, TaskTimer.LastTimed(data));
        ProjectList.SetStatus(data, b, TaskItemStatus.Done, T0.AddMinutes(21));
        Assert.Equal(a.Id, TimerState.From(data).LastTaskId);
    }

    [Fact]
    public void Sessions_can_be_added_and_corrected_and_the_adjustment_stays()
    {
        var (data, a, _) = Sample();
        TaskTimer.SetSession(a, null, T0, T0.AddHours(2), T0);
        ProjectList.SetSpentHours(a, 3, T0);
        Assert.Equal(60, a.ManualAdjustmentMinutes);

        a.Sessions[0].NeedsReview = true;
        TaskTimer.SetSession(a, a.Sessions[0], T0, T0.AddHours(1), T0);
        Assert.False(a.Sessions[0].NeedsReview);
        Assert.Equal(2, ProjectList.SpentHours(a));
        Assert.Throws<InvalidOperationException>(() => TaskTimer.SetSession(a, null, T0, T0, T0));
        Assert.Single(a.Sessions);
        Assert.Empty(DataRules.Validate(data));
    }

    [Fact]
    public void Edited_times_keep_unchanged_seconds_and_can_pass_midnight()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(1), "test", "test");
        var day = new DateOnly(2026, 12, 23);
        var session = new TimeSession { Start = T0.AddSeconds(20), End = T0.AddSeconds(50) }; // 10:00:20 – 10:00:50 local
        Assert.Equal((session.Start, session.End), TaskTimer.ResolveTimes(session, day, new(10, 0), new(10, 0), zone));
        Assert.Equal((session.Start, T0.AddMinutes(90)), TaskTimer.ResolveTimes(session, day, new(10, 0), new(11, 30), zone));
        Assert.Null(TaskTimer.ResolveTimes(null, day, new(10, 0), new(10, 0), zone));
        var night = TaskTimer.ResolveTimes(null, day, new(23, 0), new(0, 30), zone)!.Value;
        Assert.Equal(TimeSpan.FromMinutes(90), night.End - night.Start);
        Assert.Equal(T0.AddHours(13), night.Start);
    }

    [Theory]
    [InlineData("9:30", 9, 30)]
    [InlineData(" 14.05 ", 14, 5)]
    [InlineData("1405", 14, 5)]
    [InlineData("930", 9, 30)]
    [InlineData("14", 14, 0)]
    public void Times_can_be_typed_in_short(string text, int hour, int minute) => Assert.Equal(new TimeOnly(hour, minute), TaskTimer.ParseTime(text));

    [Theory]
    [InlineData("")]
    [InlineData("24:00")]
    [InlineData("9:5")]
    [InlineData("12:60")]
    [InlineData("-1:00")]
    [InlineData("abc")]
    public void Other_text_is_not_a_time(string text) => Assert.Null(TaskTimer.ParseTime(text));

    [Theory]
    [InlineData(0, "0m")]
    [InlineData(59, "59m")]
    [InlineData(83, "1h 23m")]
    public void Elapsed_time_is_short(int minutes, string text) => Assert.Equal(text, TaskTimer.Format(TimeSpan.FromMinutes(minutes) + TimeSpan.FromSeconds(59)));
}
