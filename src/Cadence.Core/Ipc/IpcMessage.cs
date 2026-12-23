using System.Text.Json.Serialization;
using Cadence.Core.Model;

namespace Cadence.Core.Ipc;

/// <summary>Messages between Tray and App: newline-delimited JSON, discriminated by "type".</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Hello), "hello")]
[JsonDerivedType(typeof(OpenDashboard), "openDashboard")]
[JsonDerivedType(typeof(Shutdown), "shutdown")]
[JsonDerivedType(typeof(AcquireWriter), "acquireWriter")]
[JsonDerivedType(typeof(WriterGranted), "writerGranted")]
[JsonDerivedType(typeof(ReleaseWriter), "releaseWriter")]
[JsonDerivedType(typeof(TimerState), "timerState")]
[JsonDerivedType(typeof(TimerCommand), "timerCommand")]
[JsonDerivedType(typeof(OpenTask), "openTask")]
[JsonDerivedType(typeof(SetStartup), "setStartup")]
[JsonDerivedType(typeof(StartupInfo), "startupInfo")]
public abstract record IpcMessage;

/// <summary>First message each side sends. Process is "tray" or "app".</summary>
public sealed record Hello(string Process, int Pid) : IpcMessage;

/// <summary>Tray→App: bring the window to front. Second Tray instance→Tray: open (or launch) the dashboard.</summary>
public sealed record OpenDashboard : IpcMessage;

/// <summary>Tray→App: the user chose Quit; close the window and exit.</summary>
public sealed record Shutdown : IpcMessage;

/// <summary>App→Tray at start: App wants to be the data writer.</summary>
public sealed record AcquireWriter : IpcMessage;

/// <summary>Tray→App: Tray has flushed its writes; App is the writer now. Revision of data.json, if any.</summary>
public sealed record WriterGranted(long? Revision) : IpcMessage;

/// <summary>App→Tray on close, after its last save: the Tray is the writer again.</summary>
public sealed record ReleaseWriter(long? Revision) : IpcMessage;

/// <summary>
/// App→Tray after loading, after every change to it, and on reconnecting. Also all the Tray remembers of the data
/// between its own writes: the timer (TaskId null: none runs), the intervals, and the task "Resume" would start.
/// </summary>
public sealed record TimerState : IpcMessage
{
    public Guid? TaskId { get; init; }
    public string Title { get; init; } = "";
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset LastConfirmedAt { get; init; }
    public DateTimeOffset? ReminderSentAt { get; init; }
    /// <summary>Only the machine that owns the timer sends reminders for it.</summary>
    public Guid MachineId { get; init; }
    public int IntervalMinutes { get; init; }
    public int TimeoutMinutes { get; init; }
    public Guid? LastTaskId { get; init; }
    public string LastTitle { get; init; } = "";

    public static TimerState From(DataPayload data)
    {
        var last = TaskTimer.LastTimed(data);
        var state = new TimerState
        {
            IntervalMinutes = data.Settings.ReminderIntervalMinutes,
            TimeoutMinutes = data.Settings.ReminderTimeoutMinutes,
            LastTaskId = last?.Id,
            LastTitle = last?.Title ?? "",
        };
        return data.Timer is not { } timer || data.Tasks.Find(t => t.Id == timer.TaskId) is not { } task ? state : state with
        {
            TaskId = task.Id,
            Title = task.Title,
            StartedAt = timer.StartedAt,
            LastConfirmedAt = timer.LastConfirmedAt,
            ReminderSentAt = timer.ReminderSentAt,
            MachineId = timer.MachineId,
        };
    }
}

public enum TimerCommandKind { Start, Stop, Confirm, Remind }

/// <summary>
/// Tray→App while App is the writer; otherwise the Tray applies it itself (<see cref="TaskTimer.Apply"/>). TaskId and
/// StartedAt say which timer is meant (Start only needs TaskId), At is when it happened.
/// </summary>
public sealed record TimerCommand(TimerCommandKind Kind, Guid TaskId, DateTimeOffset StartedAt, DateTimeOffset At,
    SessionEndReason Reason = SessionEndReason.Manual) : IpcMessage;

/// <summary>Tray→App: come to the front with a task open, at its last session if Time.</summary>
public sealed record OpenTask(Guid TaskId, bool Time) : IpcMessage;

/// <summary>
/// App→Tray, from Settings: turn "Start with Windows" on or off, or only ask (null). Windows shows a startup task only
/// to its own app in the package, which is the Tray.
/// </summary>
public sealed record SetStartup(bool? On) : IpcMessage;

/// <summary>Tray→App, the answer: a Windows.ApplicationModel.StartupTaskState, or null if Windows gave none.</summary>
public sealed record StartupInfo(int? State) : IpcMessage;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(IpcMessage))]
internal sealed partial class IpcJsonContext : JsonSerializerContext;
