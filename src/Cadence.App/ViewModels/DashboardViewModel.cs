using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Cadence.Services;

namespace Cadence.ViewModels;

/// <summary>A day's column header in This week.</summary>
public partial class DayViewModel(DateOnly date, DateOnly today) : ObservableObject
{
    public DateOnly Date { get; } = date;
    public bool IsToday { get; } = date == today;
    /// <summary>Monday</summary>
    public string Name => Date.ToString("dddd", CultureInfo.InvariantCulture);
    /// <summary>21 Dec</summary>
    public string DateText => Date.ToString("d MMM", CultureInfo.InvariantCulture);
    public string AddItemName => $"Add item on {Name}";
}

/// <summary>The dashboard page: This week, the projects band, the launcher and the week planner.</summary>
public sealed partial class DashboardViewModel : ObservableObject
{
    private DateOnly _today;

    internal DashboardViewModel(DataService data, TimerViewModel timer)
    {
        _today = Today;
        ThisWeek = new ThisWeekViewModel(data, _today);
        Projects = new ProjectsViewModel(data);
        Planner = new PlannerViewModel(data, timer, _today);
        Launchers = new LaunchersViewModel(data);
    }

    /// <summary>Set by --today (dev/screenshots): pretends it is that day, to see overdue items.</summary>
    internal static DateOnly? TodayOverride { get; set; }

    internal static DateOnly Today => TodayOverride ?? DateOnly.FromDateTime(DateTime.Now);

    // ------------------------------------------------------------ This week

    public ThisWeekViewModel ThisWeek { get; }

    // ------------------------------------------------------------ Projects band

    public ProjectsViewModel Projects { get; }

    // ------------------------------------------------------------ Launcher

    public LaunchersViewModel Launchers { get; }

    // ------------------------------------------------------------ Week planner

    public PlannerViewModel Planner { get; }

    // ------------------------------------------------------------ shared

    /// <summary>Call when the window is activated: moves "today" (and This week) on after midnight.</summary>
    public void CheckDate()
    {
        var today = Today;
        if (today == _today) return;
        _today = today;
        ThisWeek.SetToday(today);
        Planner.SetToday(today);
    }
}
