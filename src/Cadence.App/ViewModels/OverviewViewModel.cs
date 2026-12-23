using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Cadence.Core.Dates;
using Cadence.Core.Model;
using Cadence.Services;

namespace Cadence.ViewModels;

/// <summary>A bar of the Overview tab: an epic's hours. A value; replaced, never updated.</summary>
/// <param name="Color">The epic's; null: no epic.</param>
/// <param name="Part">0..1 of the track.</param>
/// <param name="IsOver">More time spent than estimated.</param>
public sealed partial record TimeBar(string Name, string? Color, double Part, string Text, bool IsOver, string Tip)
{
    public SolidColorBrush? Brush => Color is null ? null : Ui.Brush(Color);
    public GridLength Filled => new(Part, GridUnitType.Star);
    public GridLength Rest => new(1 - Part, GridUnitType.Star);
}

/// <summary>A project's Overview tab: spent against estimate per epic, and the hours per epic in a week. <see cref="ProjectViewModel"/> refreshes it.</summary>
public sealed partial class OverviewViewModel : ObservableObject
{
    private readonly DataService _data;
    private readonly Guid _projectId;
    private DateOnly _monday = Week.MondayOf(DashboardViewModel.Today);

    internal OverviewViewModel(DataService data, Guid projectId)
    {
        _data = data;
        _projectId = projectId;
        Refresh();
    }

    // ---------------------------------------------------------------- totals

    public ObservableCollection<TimeBar> Totals { get; } = [];

    /// <summary><c>42h / 60h</c></summary>
    [ObservableProperty]
    public partial string Total { get; set; } = "";

    // ---------------------------------------------------------------- week

    public ObservableCollection<TimeBar> WeekBars { get; } = [];

    [ObservableProperty]
    public partial string WeekTitle { get; set; } = "";

    [ObservableProperty]
    public partial string WeekTotal { get; set; } = "";

    [ObservableProperty]
    public partial bool WeekIsEmpty { get; set; }

    /// <summary>Some time in the totals can't be in any week.</summary>
    [ObservableProperty]
    public partial bool HasAdjustments { get; set; }

    [RelayCommand]
    private void PreviousWeek() => ShowWeek(_monday.AddDays(-7));

    [RelayCommand(CanExecute = nameof(IsEarlierWeek))]
    private void NextWeek() => ShowWeek(_monday.AddDays(7));

    [RelayCommand(CanExecute = nameof(IsEarlierWeek))]
    private void ThisWeek() => ShowWeek(Week.MondayOf(DashboardViewModel.Today));

    private bool IsEarlierWeek() => _monday < Week.MondayOf(DashboardViewModel.Today);

    private void ShowWeek(DateOnly monday)
    {
        _monday = monday;
        Refresh();
    }

    internal void Refresh()
    {
        var epics = TimeSummary.ByEpic(_data.Data, _projectId);
        var totals = ProjectList.Totals(epics.SelectMany(e => e.Tasks));
        Total = totals.TimeText;
        HasAdjustments = epics.Exists(e => e.Tasks.Exists(t => t.ManualAdjustmentMinutes != 0));
        Show(Totals, epics.Select(e =>
        {
            var (spent, estimate) = ProjectList.Totals(e.Tasks) is var t ? (t.SpentHours, t.EstimateHours) : default;
            var over = estimate > 0 && spent > estimate;
            return Bar(e.Epic, estimate > 0 ? spent / estimate : 0,
                estimate > 0 ? $"{ProjectList.FormatHours(spent)} / {ProjectList.FormatHours(estimate)}" : ProjectList.FormatHours(spent), over,
                estimate > 0 ? $"{ProjectList.FormatHours(spent)} spent of {ProjectList.FormatHours(estimate)} estimated{(over ? ", over the estimate" : "")}" : $"{ProjectList.FormatHours(spent)} spent, no estimate");
        }));

        var week = epics.ConvertAll(e => (e.Epic, Hours: TimeSummary.WeekHours(e.Tasks, _monday, TimeZoneInfo.Local)));
        var most = week.Select(w => w.Hours).DefaultIfEmpty().Max();
        var sum = week.Sum(w => w.Hours);
        WeekTitle = $"Week {Week.IsoNumber(_monday)} · {Week.FormatRange(_monday)}";
        WeekTotal = Time(sum);
        WeekIsEmpty = sum == 0;
        // Epics without time stay out; the order stays that of the epics, so a week looks like the next one.
        Show(WeekBars, week.Where(w => w.Hours > 0).Select(w => Bar(w.Epic, w.Hours / most, Time(w.Hours), false, $"{Time(w.Hours)}, {w.Hours / sum:0%} of this week")));
        NextWeekCommand.NotifyCanExecuteChanged();
        ThisWeekCommand.NotifyCanExecuteChanged();

        static string Time(double hours) => TaskTimer.Format(TimeSpan.FromHours(hours));

        static TimeBar Bar(Epic? epic, double part, string text, bool over, string tip) =>
            new(epic?.Name ?? "No epic", epic?.Color, Math.Clamp(part, 0, 1), text, over, tip);
    }

    private static void Show(ObservableCollection<TimeBar> list, IEnumerable<TimeBar> bars)
    {
        var wanted = bars.ToList();
        if (list.SequenceEqual(wanted)) return;
        list.Clear();
        foreach (var bar in wanted) list.Add(bar);
    }
}
