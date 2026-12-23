using CommunityToolkit.Mvvm.ComponentModel;
using Cadence.Core.Model;
using Cadence.Services;

namespace Cadence.ViewModels;

/// <summary>Settings → Timer: how often the reminder asks and how long it waits, stored in the shared settings.</summary>
public sealed partial class TimerSettingsViewModel : ObservableObject
{
    private const int Custom = 3;
    /// <summary>Minutes of each choice, in <see cref="IntervalNames"/> order; 0 is never.</summary>
    private static readonly int[] Presets = [15, 30, 60, -1, 0];

    private readonly DataService _data;
    private bool _loading;

    internal TimerSettingsViewModel(DataService data)
    {
        _data = data;
        data.Changed += Load;
        Load();
    }

    public string[] IntervalNames { get; } = ["Every 15 minutes", "Every 30 minutes", "Every hour", "Custom", "Never"];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustom), nameof(HasReminder))]
    public partial int IntervalIndex { get; set; } = -1;

    /// <summary>A NumberBox value: NaN when the box was cleared.</summary>
    [ObservableProperty]
    public partial double CustomMinutes { get; set; } = 60;

    public bool IsCustom => IntervalIndex == Custom;

    /// <summary>Without a reminder there is nothing to leave unanswered.</summary>
    public bool HasReminder => IntervalIndex >= 0 && Presets[IntervalIndex] != 0;

    /// <summary>A NumberBox value, like <see cref="CustomMinutes"/>.</summary>
    [ObservableProperty]
    public partial double TimeoutMinutes { get; set; } = 15;

    partial void OnIntervalIndexChanged(int value)
    {
        if (value >= 0) Store(value == Custom ? (int)CustomMinutes : Presets[value]);
    }

    partial void OnCustomMinutesChanged(double oldValue, double newValue)
    {
        if (_loading) return;
        var minutes = Whole(oldValue, newValue);
        if (minutes != newValue) CustomMinutes = minutes; // comes back here with a whole number
        else Store((int)minutes);
    }

    partial void OnTimeoutMinutesChanged(double oldValue, double newValue)
    {
        if (_loading) return;
        var minutes = Whole(oldValue, newValue);
        if (minutes != newValue) { TimeoutMinutes = minutes; return; }
        if ((int)minutes == _data.Data.Settings.ReminderTimeoutMinutes) return;
        _data.Data.Settings.ReminderTimeoutMinutes = (int)minutes;
        _data.MarkChanged();
    }

    private static double Whole(double oldValue, double newValue) =>
        double.IsNaN(newValue) ? oldValue : Math.Clamp(Math.Round(newValue), 1, 1440);

    private void Load()
    {
        var minutes = Math.Max(0, _data.Data.Settings.ReminderIntervalMinutes);
        _loading = true;
        // "Custom" stays selected when its number happens to be one of the presets.
        if (!IsCustom || minutes == 0) IntervalIndex = Array.IndexOf(Presets, minutes) is >= 0 and var i ? i : Custom;
        if (minutes > 0) CustomMinutes = minutes;
        TimeoutMinutes = Math.Max(1, _data.Data.Settings.ReminderTimeoutMinutes);
        _loading = false;
    }

    private void Store(int minutes)
    {
        if (_loading || minutes == _data.Data.Settings.ReminderIntervalMinutes) return;
        TaskTimer.SetInterval(_data.Data, minutes, DateTimeOffset.UtcNow, _data.Machine.MachineId);
        _data.MarkChanged();
    }
}
