using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cadence.Core.Model;

namespace Cadence.ViewModels;

/// <summary>A row of the time log. A value; replaced, never updated.</summary>
public sealed record SessionRow(Guid Id, string Day, string Times, string Duration, string Note)
{
    internal static SessionRow From(TimeSession s)
    {
        var c = CultureInfo.InvariantCulture;
        var (start, end) = (s.Start.ToLocalTime(), s.End.ToLocalTime());
        return new(s.Id, start.ToString(start.Year == DashboardViewModel.Today.Year ? "ddd d MMM" : "d MMM yyyy", c),
            $"{start.ToString("H:mm", c)} – {end.ToString(end.Date == start.Date ? "H:mm" : "ddd H:mm", c)}", TaskTimer.Format(s.End - s.Start),
            s.EndReason switch
            {
                SessionEndReason.ReminderNo => "Stopped at the reminder",
                SessionEndReason.ReminderTimeout => "Auto-stopped",
                SessionEndReason.Suspend => "PC went to sleep",
                SessionEndReason.Shutdown => "PC shut down",
                SessionEndReason.Recovered => "Ended unexpectedly",
                _ => "",
            });
    }

    public override string ToString() => string.Join(", ", new[] { Day, Times, Duration, Note }.Where(s => s.Length > 0));
    public string DeleteName => $"Delete session {this}";
}

/// <summary>The fields to change a session, or to add one by hand.</summary>
public sealed partial class SessionEditViewModel : ObservableObject
{
    private readonly TimeSession? _session;
    private readonly Action<DateTimeOffset, DateTimeOffset> _save;

    internal SessionEditViewModel(TimeSession? session, Action<DateTimeOffset, DateTimeOffset> save)
    {
        _session = session;
        _save = save;
        Day = Ui.ToPicker(session is null ? DashboardViewModel.Today : DateOnly.FromDateTime(session.Start.LocalDateTime));
        if (session is null) return;
        Start = Text(session.Start);
        End = Text(session.End);
    }

    public string Heading => _session is null ? "Add session" : "Edit session";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hint))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial DateTimeOffset? Day { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hint))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Start { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hint))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string End { get; set; } = "";

    /// <summary>The duration, or what's wrong.</summary>
    public string Hint
    {
        get
        {
            if (TaskTimer.ParseTime(Start) is null || TaskTimer.ParseTime(End) is null) return "Times like 9:30 or 14:05";
            if (Resolve() is not var (start, end)) return "The end must be after the start";
            return TaskTimer.Format(end - start) + (end.LocalDateTime.Date > start.LocalDateTime.Date ? ", ends the next day" : "");
        }
    }

    public event Action? Closed;

    private bool CanSave() => Resolve() is not null;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        if (Resolve() is not var (start, end)) return;
        Closed?.Invoke();
        _save(start, end);
    }

    private (DateTimeOffset Start, DateTimeOffset End)? Resolve() =>
        Ui.FromPicker(Day) is { } day && TaskTimer.ParseTime(Start) is { } start && TaskTimer.ParseTime(End) is { } end
            ? TaskTimer.ResolveTimes(_session, day, start, end, TimeZoneInfo.Local) : null;

    private static string Text(DateTimeOffset at) => at.ToLocalTime().ToString("H:mm", CultureInfo.InvariantCulture);
}
