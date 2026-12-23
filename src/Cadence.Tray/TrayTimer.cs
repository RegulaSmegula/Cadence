using Cadence.Core;
using Cadence.Core.Ipc;
using Cadence.Core.Logging;
using Cadence.Core.Model;
using Cadence.Core.Storage;

namespace Cadence.Tray;

/// <summary>
/// The timer in the Tray: the reminder loop, stopping at sleep and shutdown, and recovery after a
/// crash. Every change is a <see cref="TimerCommand"/>: sent to the App while that is the data writer, applied to
/// data.json here otherwise. UI thread only.
/// </summary>
internal static class TrayTimer
{
    /// <summary>The Tray looks at a running timer each minute; after a longer gap the PC slept without telling us.</summary>
    private static readonly TimeSpan MaxGap = TimeSpan.FromMinutes(10);

    private static readonly System.Threading.Timer Alarm = new(_ => TrayHost.Post(OnAlarm));
    private static System.Threading.Timer? _heartbeat;
    private static readonly MachineState Machine = MachineState.Load(AppPaths.MachineState);

    /// <summary>A stop that isn't in the data yet; also in tray-state.json, so it survives a shutdown.</summary>
    private static TimerCommand? _stop;
    /// <summary>
    /// No timer state seen since this process started, and no dashboard was running then: a timer of this PC in the
    /// first state is a leftover. Until then the old heartbeat must not be overwritten (the data folder may be on a
    /// drive that isn't there yet).
    /// </summary>
    private static bool _starting;
    /// <summary>The previous Tray exited for an update a moment ago: its timer isn't a leftover, it goes on.</summary>
    private static bool _goesOn;
    /// <summary>This Tray exits for an update.</summary>
    private static bool _keep;
    private static DateTimeOffset? _aliveBefore;
    private static DateTimeOffset _lastLook;
    private static long? _revision;

    /// <summary>As the user should see it: idle as soon as a stop was asked for.</summary>
    public static TimerState State { get; private set; } = new();

    private static bool IsMine => IsMineIn(State);
    private static bool IsMineIn(TimerState state) => state.TaskId is not null && state.MachineId == Machine.MachineId;

    public static string Elapsed => TaskTimer.Format(DateTimeOffset.UtcNow - State.StartedAt);

    /// <param name="appRunning">A dashboard is alive (the Tray was restarted): it will connect and send the state.</param>
    public static void Init(bool appRunning)
    {
        var before = TrayState.Read(AppPaths.TrayState);
        _stop = before?.PendingStop;
        _aliveBefore = before?.LastAliveAt;
        _starting = !appRunning;
        _goesOn = before is { KeepTimer: true } && DateTimeOffset.UtcNow - before.LastAliveAt < MaxGap;
        if (!appRunning) Reload();
        _heartbeat = new System.Threading.Timer(_ => TrayHost.Post(OnHeartbeat), null, TimeSpan.Zero, TimeSpan.FromMinutes(5));
    }

    // ---------------------------------------------------------------- actions

    /// <summary>Ends the timer, whichever PC started it.</summary>
    public static void Stop(DateTimeOffset at, SessionEndReason reason)
    {
        if (State.TaskId is not { } task) return;
        Log.Info($"timer: stop at {at.ToLocalTime():HH:mm:ss}, reason {reason}");
        _stop = new TimerCommand(TimerCommandKind.Stop, task, State.StartedAt, at, reason);
        State = State with { TaskId = null, LastTaskId = task, LastTitle = State.Title };
        SaveTrayState(); // first: at a shutdown this may be all there's time for
        Update();
        Deliver(_stop);
    }

    /// <summary>This PC goes to sleep or shuts down, or the user quits: only its own timer ends.</summary>
    public static void StopMine(SessionEndReason reason)
    {
        if (IsMine) Stop(DateTimeOffset.UtcNow, reason);
    }

    /// <summary>The next Tray, started by the installer, goes on with the timer. Longer than <see cref="MaxGap"/> without one ends it now.</summary>
    public static void KeepForNextTray()
    {
        _keep = true;
        SaveTrayState();
    }

    public static void Resume(Guid task)
    {
        if (!Deliver(new TimerCommand(TimerCommandKind.Start, task, default, DateTimeOffset.UtcNow))) TrayHost.ShowDashboard(); // it shows what's wrong
    }

    /// <summary>The user answered a reminder: yes, no, or a click on the notification itself ("open": still there, so yes).</summary>
    public static void OnAnswer(string answer, Guid task, DateTimeOffset startedAt)
    {
        var current = State.TaskId == task && State.StartedAt == startedAt;
        Log.Info($"reminder: answer {answer}{(current ? "" : " (that timer isn't running any more)")}");
        if (current && answer == "no") Stop(DateTimeOffset.UtcNow, SessionEndReason.ReminderNo);
        else if (current)
        {
            var now = DateTimeOffset.UtcNow;
            State = State with { LastConfirmedAt = now, ReminderSentAt = null };
            Update();
            Deliver(new TimerCommand(TimerCommandKind.Confirm, task, startedAt, now));
            if (answer == "yes") return;
        }
        TrayHost.OpenTask(task, time: State.TaskId != task);
    }

    // ---------------------------------------------------------------- state

    /// <summary>The App is the writer and says how things are.</summary>
    public static void OnAppState(TimerState state) => SetState(state);

    /// <summary>The Tray is the writer (again): reads the state from data.json.</summary>
    public static void Reload()
    {
        if (Load() is var (_, data)) SetState(TimerState.From(data));
        Trim();
    }

    /// <summary>Another PC may have changed the data since; looks at the header only.</summary>
    public static void ReloadIfChanged()
    {
        if (TrayHost.AppIsWriter || TrayHost.DataRevision() == _revision) return;
        Reload();
    }

    private static void SetState(TimerState state)
    {
        TimerCommand? again = null;
        if (_stop is { } stop)
        {
            if (state.TaskId == stop.TaskId && state.StartedAt == stop.StartedAt)
            {
                state = state with { TaskId = null };
                again = stop;
            }
            else _stop = null; // it's in the data
        }
        var leftover = _starting && !_goesOn && again is null && IsMineIn(state);
        _starting = false;
        if (state.TaskId is not null && state.StartedAt != State.StartedAt) _lastLook = DateTimeOffset.UtcNow;
        if (state.TaskId != State.TaskId) Log.Info($"timer: {(state.TaskId is null ? "idle" : IsMineIn(state) ? "running" : "running on another PC")}");
        State = state;
        if (leftover)
        {
            Stop(TaskTimer.RecoveredEnd(state, _aliveBefore), SessionEndReason.Recovered);
            return;
        }
        SaveTrayState();
        Update();
        if (again is not null) Deliver(again);
    }

    /// <summary>False: it couldn't be written. A stop stays pending then and is tried again.</summary>
    private static bool Deliver(TimerCommand command) => TrayHost.SendToWriter(command) || ApplyHere(command);

    private static bool ApplyHere(TimerCommand command)
    {
        try
        {
            if (Load() is not var (store, data)) return false;
            if (TaskTimer.Apply(data, command, Machine.MachineId, MachineState.MachineName))
            {
                var result = store.Save(data);
                Log.Info($"timer: {command.Kind} written by tray: {result}, rev {store.Loaded?.Revision}");
                if (result != SaveResult.Saved) return false;
                _revision = store.Loaded?.Revision;
            }
            SetState(TimerState.From(data));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error($"timer: couldn't write {command.Kind}", e);
            return false;
        }
        finally { Trim(); }
    }

    /// <summary>
    /// Reads data.json for a change or the state; the caller lets go of it right after. Null when it can't be used now:
    /// no folder, unreadable, or this PC's last save isn't in it, which only the dashboard can sort out.
    /// </summary>
    private static (DataStore Store, DataPayload Data)? Load()
    {
        try
        {
            var folder = MachineState.Load(AppPaths.MachineState).DataFolder; // the App may have changed it
            if (folder is null) return null;
            var store = new DataStore(folder, AppPaths.LocalRoot, Machine.MachineId, MachineState.MachineName);
            var data = store.Load(snapshotFirst: false);
            if (store.CheckDivergence() is not null)
            {
                Log.Error("data: not the version this PC saved last (or missing); leaving it to the dashboard");
                return null;
            }
            _revision = store.Loaded?.Revision;
            return (store, data);
        }
        catch (Exception e) when (e is DataFileException or IOException or UnauthorizedAccessException)
        {
            Log.Error("data: couldn't be read by the tray", e);
            return null;
        }
    }

    /// <summary>Gives the memory of the loaded data back (the Tray stays tiny).</summary>
    private static void Trim() => GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);

    // ---------------------------------------------------------------- clock

    private static void OnHeartbeat()
    {
        // The data couldn't be read at the start, or a stop couldn't be written: try again.
        if ((_starting || _stop is not null) && !TrayHost.AppIsWriter) Reload();
        SaveTrayState();
    }

    private static void SaveTrayState()
    {
        if (_starting) return;
        try { TrayState.Write(new TrayState(DateTimeOffset.UtcNow, _stop, _keep), AppPaths.TrayState); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("heartbeat write failed", e); }
    }

    private static void OnAlarm()
    {
        var now = DateTimeOffset.UtcNow;
        if (IsMine)
        {
            var last = _lastLook;
            _lastLook = now;
            if (now - last > MaxGap)
            {
                Log.Info($"timer: nothing heard for {TaskTimer.Format(now - last)}; the PC must have slept");
                Stop(last > State.LastConfirmedAt ? last : State.LastConfirmedAt, SessionEndReason.Recovered);
                return;
            }
            switch (TaskTimer.Next(State, now))
            {
                case TimerStep.Remind:
                    Log.Info("reminder: asking");
                    State = State with { ReminderSentAt = now };
                    Reminder.Show(State);
                    Deliver(new TimerCommand(TimerCommandKind.Remind, State.TaskId!.Value, State.StartedAt, now));
                    break;
                case TimerStep.TimeOut:
                    Stop(State.ReminderSentAt!.Value, SessionEndReason.ReminderTimeout);
                    return;
            }
        }
        Update();
    }

    /// <summary>Shows the state in the tray and sets the alarm for the next minute, reminder or timeout. Idle: nothing runs.</summary>
    private static void Update()
    {
        TrayHost.ShowTimer();
        if (State.TaskId is null || State.ReminderSentAt is null) Reminder.Remove();
        if (State.TaskId is null)
        {
            Alarm.Change(Timeout.Infinite, Timeout.Infinite);
            return;
        }
        var now = DateTimeOffset.UtcNow;
        var elapsed = now - State.StartedAt;
        var wait = TimeSpan.FromMinutes(1) - TimeSpan.FromTicks(Math.Max(0, elapsed.Ticks) % TimeSpan.TicksPerMinute);
        if (IsMine && TaskTimer.NextDue(State) - now is var due && due < wait) wait = due;
        // A little late rather than early, so the minute has really passed; never in a tight loop.
        Alarm.Change(TimeSpan.FromMilliseconds(Math.Max(200, wait.TotalMilliseconds + 20)), Timeout.InfiniteTimeSpan);
    }
}
