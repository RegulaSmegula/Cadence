using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cadence.Core.Dates;
using Cadence.Core.Model;
using Cadence.Services;

namespace Cadence.ViewModels;

/// <summary>
/// An epic's due date (on its day, and in the deadlines strip) or a sprint (on its first and last day, and under the
/// week's title). A value; replaced, never updated.
/// </summary>
public sealed record PlannerChip(bool IsSprint, Guid Id, string Color, string Text, string Description, DueState State)
{
    public string Glyph => IsSprint ? "\uE8F4" : "\uE7C1";
}

/// <summary>A day of the week planner. The seven stay the same objects (and views) while the week changes.</summary>
public sealed partial class PlannerDayViewModel(PlannerViewModel owner, bool isFirst) : ObservableObject
{
    public DateOnly Date { get; private set; }
    public bool IsToday { get; private set; }
    public bool IsFirst { get; } = isFirst;
    /// <summary>Mon 21</summary>
    public string ShortName => Date.ToString("ddd d", CultureInfo.InvariantCulture);
    /// <summary>Monday 21 December</summary>
    public string LongName => Date.ToString("dddd d MMMM", CultureInfo.InvariantCulture);
    public string AddName => $"Add tasks on {LongName}";
    public ObservableCollection<TaskCardViewModel> Cards { get; } = [];
    /// <summary>Sprints that start or end, and epics that are due.</summary>
    public ObservableCollection<PlannerChip> Chips { get; } = [];

    internal void SetDate(DateOnly date, DateOnly today)
    {
        Date = date;
        IsToday = date == today;
        OnPropertyChanged(string.Empty);
    }

    /// <summary>A card was dropped in the gap above card number <paramref name="gap"/>.</summary>
    internal void Drop(TaskCardViewModel card, int gap) => owner.Schedule(card.Id, Date, gap < Cards.Count ? Cards[gap].Id : null);

    internal TaskPickerViewModel CreatePicker() => owner.CreatePicker(Date);
}

/// <summary>The week planner: project tasks on the days of any week, and epic deadlines.</summary>
public sealed partial class PlannerViewModel : ObservableObject
{
    private readonly DataService _data;
    private readonly TimerViewModel _timer;
    private readonly Dictionary<Guid, TaskCardViewModel> _cards = [];
    private DateOnly _today;
    private DateOnly _monday;

    internal PlannerViewModel(DataService data, TimerViewModel timer, DateOnly today)
    {
        _data = data;
        _timer = timer;
        timer.Ticked += () => TaskCardViewModel.Tick(_cards.Values);
        _today = today;
        Days = [.. Enumerable.Range(0, 7).Select(i => new PlannerDayViewModel(this, i == 0))];
        data.Changed += Refresh;
        ShowWeek(Week.MondayOf(today));
    }

    public PlannerDayViewModel[] Days { get; }

    /// <summary>Unfinished epics that are overdue or due within 14 days.</summary>
    public ObservableCollection<PlannerChip> Deadlines { get; } = [];

    /// <summary>The sprints that are on during the shown week.</summary>
    public ObservableCollection<PlannerChip> Sprints { get; } = [];

    [ObservableProperty]
    public partial bool HasSprints { get; set; }

    /// <summary><c>Week 52 · 21–27 Dec 2026</c></summary>
    [ObservableProperty]
    public partial string Title { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GoToCurrentWeekCommand))]
    public partial bool IsCurrentWeek { get; set; }

    /// <summary>Nothing planned this week; the hint shares its place with the deadlines.</summary>
    [ObservableProperty]
    public partial bool ShowHint { get; set; }

    [RelayCommand]
    private void PreviousWeek() => ShowWeek(_monday.AddDays(-7));

    [RelayCommand]
    private void NextWeek() => ShowWeek(_monday.AddDays(7));

    [RelayCommand(CanExecute = nameof(CanGoToCurrentWeek))]
    private void GoToCurrentWeek() => ShowWeek(Week.MondayOf(_today));

    private bool CanGoToCurrentWeek() => !IsCurrentWeek;

    /// <summary>After midnight. A planner on the current week moves along with it.</summary>
    internal void SetToday(DateOnly today)
    {
        _today = today;
        ShowWeek(IsCurrentWeek ? Week.MondayOf(today) : _monday);
    }

    private void ShowWeek(DateOnly monday)
    {
        _monday = monday;
        for (var i = 0; i < 7; i++) Days[i].SetDate(monday.AddDays(i), _today);
        Title = $"Week {Week.IsoNumber(monday)} · {Week.FormatRange(monday)}";
        IsCurrentWeek = monday == Week.MondayOf(_today);
        Refresh();
    }

    private void Refresh()
    {
        var data = _data.Data;
        var projects = data.Projects.ToDictionary(p => p.Id);
        var epics = data.Epics.ToDictionary(e => e.Id);
        var used = new HashSet<Guid>();
        foreach (var day in Days)
        {
            var cards = new List<TaskCardViewModel>();
            foreach (var task in Planner.Day(data, day.Date))
            {
                if (task.ProjectId is not { } id || !projects.TryGetValue(id, out var project)) continue; // damaged data
                if (!_cards.TryGetValue(task.Id, out var card)) _cards[task.Id] = card = new TaskCardViewModel(task.Id, _timer, SetDone);
                card.Update(task, project, task.EpicId is { } epic ? epics.GetValueOrDefault(epic) : null, _today);
                cards.Add(card);
                used.Add(task.Id);
            }
            Ui.Sync(day.Cards, cards);
            Replace(day.Chips,
            [
                .. Planner.SprintEdges(data, day.Date).Select(s => SprintChip(s.Sprint, $"{s.Sprint.Name} {(!s.Ends ? "starts" : s.Sprint.State == SprintState.Completed ? "ended" : "ends")}", s.Ends)),
                .. Planner.DueOn(data, day.Date).Select(e => Chip(e, e.Name)),
            ]);
        }
        foreach (var id in _cards.Keys.Where(id => !used.Contains(id)).ToList()) _cards.Remove(id);
        Replace(Deadlines, Planner.Deadlines(data, _today).Select(e => Chip(e, $"{e.Name} · {DayText(e.DueDate!.Value)}")));
        Replace(Sprints, Planner.SprintsIn(data, _monday, _today).Select(s => SprintChip(s, $"{s.Name} · {projects[s.ProjectId].Name} · {SprintNote(s)}", true)));
        HasSprints = Sprints.Count > 0;
        ShowHint = used.Count == 0 && Deadlines.Count == 0;

        PlannerChip Chip(Epic epic, string text)
        {
            var state = Planner.DueStateOf(data, epic, _today);
            var due = epic.DueDate!.Value.ToString("ddd d MMM", CultureInfo.InvariantCulture);
            return new(false, epic.Id, epic.Color, text, $"{epic.Name} ({projects[epic.ProjectId].Name}), {(state == DueState.Overdue ? "was due" : "due")} {due}", state);
        }

        // Red (where it's about the end) when the sprint should have been completed by now.
        PlannerChip SprintChip(Sprint sprint, string text, bool end)
        {
            var project = projects[sprint.ProjectId];
            return new(true, sprint.Id, project.Color, text, $"{sprint.Name} ({project.Name}), {sprint.State.ToString().ToLowerInvariant()}, {ProjectList.FormatDates(sprint.Start, Planner.EndOf(sprint))}",
                end && Planner.IsOverdue(sprint, _today) ? DueState.Overdue : DueState.Normal);
        }
    }

    private string SprintNote(Sprint sprint) => sprint.State switch
    {
        SprintState.Active => $"{(Planner.IsOverdue(sprint, _today) ? "should have ended" : "ends")} {sprint.End.ToString("ddd d MMM", CultureInfo.InvariantCulture)}",
        SprintState.Planned => "planned",
        _ => "completed",
    };

    /// <summary><c>Fri 25</c>; with the month once it's past, when the day alone could be any month.</summary>
    private string DayText(DateOnly day) => day == _today ? "Today" : day.ToString(day < _today ? "ddd d MMM" : "ddd d", CultureInfo.InvariantCulture);

    private static void Replace(ObservableCollection<PlannerChip> list, IEnumerable<PlannerChip> chips)
    {
        var wanted = chips.ToList();
        if (list.SequenceEqual(wanted)) return;
        list.Clear();
        foreach (var chip in wanted) list.Add(chip);
    }

    // ---------------------------------------------------------------- operations

    /// <summary>Unticking puts the task back on To Do.</summary>
    private void SetDone(Guid id, bool done) => Change(id, t => ProjectList.SetStatus(_data.Data, t, done ? TaskItemStatus.Done : TaskItemStatus.ToDo, DateTimeOffset.UtcNow));

    internal void Schedule(Guid id, DateOnly day, Guid? before) => Change(id, t => Planner.Schedule(_data.Data, t, day, before, DateTimeOffset.UtcNow));

    private void Change(Guid id, Action<TaskItem> change)
    {
        if (_data.Data.Tasks.Find(t => t.Id == id && t.Kind == TaskKind.Project) is not { } task) return;
        change(task);
        _data.MarkChanged();
    }

    internal TaskPickerViewModel CreatePicker(DateOnly day) => new(_data, day);
}
