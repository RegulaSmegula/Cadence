using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Cadence.Core.Model;
using Cadence.Services;

namespace Cadence.ViewModels;

/// <summary>
/// The running timer, for the title-bar chip and everything else that shows it. While one runs it ticks each
/// second, which only updates texts: <see cref="DataService.Changed"/> would refresh the whole dashboard.
/// Create it before the view models that use it, so it's up to date when they handle Changed.
/// </summary>
public sealed partial class TimerViewModel : ObservableObject
{
    private readonly DataService _data;
    private readonly DispatcherQueueTimer _tick;

    internal TimerViewModel(DataService data)
    {
        _data = data;
        _tick = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _tick.Interval = TimeSpan.FromSeconds(1);
        _tick.Tick += (_, _) => Tick();
        data.Changed += Refresh;
    }

    /// <summary>The timed task; null when nothing runs.</summary>
    internal Guid? TaskId { get; private set; }

    /// <summary>Each second while a timer runs.</summary>
    internal event Action? Ticked;

    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial string Title { get; set; } = "";

    /// <summary><c>1h 23m</c></summary>
    [ObservableProperty]
    public partial string Elapsed { get; set; } = "";

    [ObservableProperty]
    public partial string Tip { get; set; } = "";

    /// <summary><c>1:23:45</c></summary>
    internal string ElapsedLong { get; private set; } = "";

    [RelayCommand]
    private void Stop()
    {
        if (TaskId is { } id) Toggle(id);
    }

    /// <summary>Stops the timer if it runs on this task, otherwise starts it there.</summary>
    internal void Toggle(Guid id)
    {
        var data = _data.Data;
        if (data.Timer?.TaskId == id) TaskTimer.Stop(data, DateTimeOffset.UtcNow, SessionEndReason.Manual);
        else if (data.Tasks.Find(t => t.Id == id && t.Kind == TaskKind.Project) is { } task)
            TaskTimer.Start(data, task, _data.Machine.MachineId, Core.Storage.MachineState.MachineName, DateTimeOffset.UtcNow);
        else return;
        _data.MarkChanged(undo: false);
    }

    /// <summary>Call before deleting tasks: logs the time of a timer that runs on one of them, so undo brings it back too.</summary>
    internal void StopFor(IEnumerable<Guid> tasks)
    {
        if (_data.Data.Timer is not { } timer || !tasks.Contains(timer.TaskId)) return;
        TaskTimer.Stop(_data.Data, DateTimeOffset.UtcNow, SessionEndReason.Manual);
        _data.MarkChanged(undo: false);
    }

    private void Refresh()
    {
        var timer = _data.Data.Timer;
        var task = timer is null ? null : _data.Data.Tasks.Find(t => t.Id == timer.TaskId);
        TaskId = task?.Id;
        if (timer is not null && task is not null)
        {
            Title = task.Title;
            var since = $"Timing since {timer.StartedAt.ToLocalTime().ToString("H:mm", CultureInfo.InvariantCulture)}";
            Tip = $"{task.Title}\n{since}{(timer.MachineId == _data.Machine.MachineId ? "" : $", running on {timer.MachineName}")}";
            Tick();
            if (!_tick.IsRunning) _tick.Start();
        }
        else _tick.Stop();
        IsRunning = task is not null;
    }

    private void Tick()
    {
        if (_data.Data.Timer is not { } timer) return;
        var time = DateTimeOffset.UtcNow - timer.StartedAt;
        if (time < TimeSpan.Zero) time = TimeSpan.Zero; // the other PC's clock is ahead
        Elapsed = TaskTimer.Format(time);
        ElapsedLong = $"{(long)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}";
        Ticked?.Invoke();
    }
}
