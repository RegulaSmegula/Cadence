using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Media;
using Cadence.Core.Model;
using Cadence.Services;

namespace Cadence.ViewModels;

/// <summary>A sprint: its row in the Sprints section, and the header of the board.</summary>
public sealed partial class SprintViewModel(Guid id) : ObservableObject
{
    public Guid Id { get; } = id;
    public string Name { get; private set; } = "";
    public string Goal { get; private set; } = "";
    public SprintState State { get; private set; }
    public string StateText { get; private set; } = "";
    public string Dates { get; private set; } = "";
    public double Progress { get; private set; }
    public string Count { get; private set; } = "";
    public string Time { get; private set; } = "";
    public bool IsActive => State == SprintState.Active;
    /// <summary>Only a planned sprint, and only while no other one is active.</summary>
    public bool CanStart { get; private set; }

    internal void Update(DataPayload data, Sprint sprint)
    {
        var totals = ProjectList.Totals(data.Tasks.Where(t => t.SprintId == sprint.Id));
        Name = sprint.Name;
        Goal = sprint.Goal ?? "";
        State = sprint.State;
        StateText = sprint.State.ToString();
        Dates = ProjectList.FormatDates(sprint.Start, sprint.End);
        Progress = totals.Progress;
        Count = totals.Total == 0 ? "No tasks" : $"{totals.Done} of {totals.Total} done";
        Time = totals.TimeText;
        CanStart = sprint.State == SprintState.Planned && SprintList.Active(data, sprint.ProjectId) is null;
        OnPropertyChanged(string.Empty);
    }

    public override string ToString() => $"{Name}, {StateText}, {Dates}, {Count}";
}

/// <summary>
/// A project task as a card, on the board or in the week planner. A planner card, which has
/// <paramref name="setDone"/>, also shows its status, a checkbox on hover, and when it's overdue.
/// </summary>
public sealed partial class TaskCardViewModel(Guid id, TimerViewModel timer, Action<Guid, bool>? setDone = null) : ObservableObject
{
    public Guid Id { get; } = id;
    public string Title { get; private set; } = "";
    public SolidColorBrush? ProjectBrush { get; private set; }
    public string Epic { get; private set; } = "";
    public SolidColorBrush? EpicBrush { get; private set; }
    /// <summary>Spent / estimate; empty without either.</summary>
    public string Time { get; private set; } = "";
    public Priority Priority { get; private set; }
    public bool HasPriority => Priority != Priority.None;
    public bool HasDescription { get; private set; }
    public bool IsDone { get; private set; }
    /// <summary>False: only a title, so no second row.</summary>
    public bool HasDetails { get; private set; }

    public bool IsPlanner => setDone is not null;
    public TaskItemStatus Status { get; private set; }
    public bool IsOverdue { get; private set; }
    /// <summary>The title's tooltip; in the planner with the project, which the card only shows as a colour.</summary>
    public string Tip { get; private set; } = "";
    public string CheckName => $"Done: {Title}";

    /// <summary>The pointer or keyboard focus is on the card.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCheck), nameof(ShowPlay))]
    public partial bool IsHot { get; set; }

    public bool IsRunning { get; private set; }
    /// <summary>The start button only shows on hover; a running card has its stop button at the bottom.</summary>
    public bool ShowPlay => IsHot && !IsRunning;

    [ObservableProperty]
    public partial string Elapsed { get; set; } = "";

    [RelayCommand]
    private void ToggleTimer() => timer.Toggle(Id);

    /// <summary>The timer ticked: updates the running card.</summary>
    internal static void Tick(IEnumerable<TaskCardViewModel> cards)
    {
        foreach (var card in cards) if (card.IsRunning) card.Elapsed = card.Timer.Elapsed;
    }

    private TimerViewModel Timer => timer;

    /// <summary>The checkbox takes the place of the status icon.</summary>
    public bool ShowCheck => IsHot || IsDone;

    [RelayCommand]
    private void ToggleDone() => setDone?.Invoke(Id, !IsDone);

    /// <param name="today">For the overdue state (planner only).</param>
    internal void Update(TaskItem task, Project project, Epic? epic, DateOnly? today = null)
    {
        Title = task.Title;
        ProjectBrush = Ui.Brush(project.Color);
        Epic = epic?.Name ?? "";
        EpicBrush = epic is null ? null : Ui.Brush(epic.Color);
        Time = ProjectList.TimeText(task);
        Priority = task.Priority;
        Status = task.Status;
        IsDone = task.Status == TaskItemStatus.Done;
        IsOverdue = today is { } t && Planner.IsOverdue(task, t);
        Tip = IsPlanner ? $"{Title}\n{project.Name}" : Title;
        IsRunning = timer.TaskId == Id;
        Elapsed = IsRunning ? timer.Elapsed : "";
        HasDescription = task.DescriptionMd is not null;
        HasDetails = epic is not null || Time.Length > 0 || HasPriority || HasDescription;
        OnPropertyChanged(string.Empty);
    }

    public override string ToString() => string.Join(", ",
        new[] { Title, Epic, Time, Priority == Priority.None ? "" : $"{Priority} priority", HasDescription ? "has a description" : "", IsPlanner ? Ui.StatusNames[(int)Status] : "", IsOverdue ? "overdue" : "", IsRunning ? "timer running" : "" }.Where(s => s.Length > 0));
}

/// <summary>A column of the board: one status.</summary>
public sealed partial class BoardColumnViewModel(SprintsViewModel owner, TaskItemStatus status) : ObservableObject
{
    public TaskItemStatus Status { get; } = status;
    public string Name { get; } = Ui.StatusNames[(int)status];
    public string AddName => $"Add a task to {Name}";
    public ObservableCollection<TaskCardViewModel> Cards { get; } = [];

    [ObservableProperty]
    public partial int Count { get; set; }

    /// <summary>False for a completed sprint: it's history.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAdd))]
    public partial bool CanEdit { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAdd))]
    public partial bool IsAdding { get; set; }

    public bool ShowAdd => CanEdit && !IsAdding;

    [ObservableProperty]
    public partial string NewTask { get; set; } = "";

    [RelayCommand]
    private void StartAdding() => IsAdding = true;

    /// <summary>Adds what was typed; the field stays ready for the next task.</summary>
    internal void Add()
    {
        var title = NewTask;
        NewTask = "";
        owner.Add(Status, title);
    }

    /// <summary>A card was dropped in the gap above card number <paramref name="gap"/>.</summary>
    internal void Drop(TaskCardViewModel card, int gap) => owner.Move(card.Id, Status, gap < Cards.Count ? Cards[gap].Id : null);
}

/// <summary>A project's sprints and its board. <see cref="ProjectViewModel"/> refreshes it.</summary>
public sealed partial class SprintsViewModel : ObservableObject, IDisposable
{
    private readonly DataService _data;
    private readonly TimerViewModel _timer;
    private readonly Dictionary<Guid, SprintViewModel> _sprints = [];
    private readonly Dictionary<Guid, TaskCardViewModel> _cards = [];
    /// <summary>A sprint opened from the Sprints section or the board's sprint menu; null: the active one.</summary>
    private Guid? _shown;
    private Guid? _active;

    internal SprintsViewModel(DataService data, TimerViewModel timer, Guid projectId)
    {
        _data = data;
        _timer = timer;
        timer.Ticked += Tick;
        ProjectId = projectId;
        Columns = [.. Enum.GetValues<TaskItemStatus>().Select(s => new BoardColumnViewModel(this, s))];
    }

    public void Dispose() => _timer.Ticked -= Tick;

    private void Tick() => TaskCardViewModel.Tick(_cards.Values);

    internal Guid ProjectId { get; }

    public ObservableCollection<SprintViewModel> Sprints { get; } = [];

    [ObservableProperty]
    public partial bool HasNoSprints { get; set; }

    // ---------------------------------------------------------------- board

    public BoardColumnViewModel[] Columns { get; }

    /// <summary>The sprint on the board: the active one unless another was chosen. Null: the empty state.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBoard))]
    public partial SprintViewModel? Board { get; set; }

    public bool HasBoard => Board is not null;

    /// <summary>The empty board's button: starts the next planned sprint, or makes one.</summary>
    [ObservableProperty]
    public partial string StartText { get; set; } = "";

    internal Guid? NextPlanned { get; private set; }

    internal void Show(Guid sprint)
    {
        _shown = sprint;
        Refresh();
    }

    internal void Add(TaskItemStatus status, string title)
    {
        if (FindBoard() is { } sprint && SprintList.AddTask(_data.Data, sprint, status, title, DateTimeOffset.UtcNow) is not null) _data.MarkChanged();
    }

    internal void Move(Guid id, TaskItemStatus status, Guid? before)
    {
        if (FindBoard() is not { } sprint || _data.Data.Tasks.Find(t => t.Id == id && t.SprintId == sprint.Id) is not { } task) return;
        SprintList.Move(_data.Data, sprint, task, status, before, DateTimeOffset.UtcNow);
        _data.MarkChanged();
    }

    private Sprint? FindBoard() => _data.Data.Sprints.Find(s => s.Id == Board?.Id);

    internal void Refresh()
    {
        var data = _data.Data;
        if (data.Projects.Find(p => p.Id == ProjectId) is not { } project) return;

        var sprints = SprintList.Sprints(data, ProjectId);
        var wanted = new List<SprintViewModel>();
        foreach (var sprint in sprints)
        {
            if (!_sprints.TryGetValue(sprint.Id, out var vm)) _sprints[sprint.Id] = vm = new SprintViewModel(sprint.Id);
            vm.Update(data, sprint);
            wanted.Add(vm);
        }
        Ui.Sync(Sprints, wanted);
        HasNoSprints = wanted.Count == 0;

        // A sprint that was started or completed puts the board back on the active one.
        var active = SprintList.Active(data, ProjectId)?.Id;
        if (active != _active) _shown = null;
        _active = active;
        var next = SprintList.NextPlanned(data, ProjectId);
        NextPlanned = next?.Id;
        StartText = next is null ? "Start a sprint" : $"Start {next.Name}";

        var board = sprints.Find(s => s.Id == _shown) ?? sprints.Find(s => s.Id == active);
        Board = board is null ? null : _sprints[board.Id];
        var epics = data.Epics.Where(e => e.ProjectId == ProjectId).ToDictionary(e => e.Id);
        var used = new HashSet<Guid>();
        foreach (var column in Columns)
        {
            var cards = new List<TaskCardViewModel>();
            foreach (var task in board is null ? [] : SprintList.Column(data, board, column.Status))
            {
                if (!_cards.TryGetValue(task.Id, out var card)) _cards[task.Id] = card = new TaskCardViewModel(task.Id, _timer);
                card.Update(task, project, task.EpicId is { } epic ? epics.GetValueOrDefault(epic) : null);
                cards.Add(card);
                used.Add(task.Id);
            }
            Ui.Sync(column.Cards, cards);
            column.Count = cards.Count;
            column.CanEdit = board is { State: not SprintState.Completed };
        }
        foreach (var id in _cards.Keys.Where(id => !used.Contains(id)).ToList()) _cards.Remove(id);
    }
}
