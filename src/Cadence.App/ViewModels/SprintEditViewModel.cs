using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Media;
using Cadence.Core.Model;
using Cadence.Services;

namespace Cadence.ViewModels;

/// <summary>An epic to add to a sprint, with its open tasks.</summary>
public sealed partial class EpicPick(Epic epic, int open)
{
    internal Guid Id { get; } = epic.Id;
    public string Name { get; } = epic.Name;
    public SolidColorBrush Brush { get; } = Ui.Brush(epic.Color);
    public string Count { get; } = open == 1 ? "1 open task" : $"{open} open tasks";
    public string CheckName => $"{Name}, {Count}";
    public bool IsSelected { get; set; }
}

/// <summary>The New sprint / Edit sprint form.</summary>
public sealed partial class SprintEditViewModel : ObservableObject
{
    private readonly DataService _data;
    private readonly Guid _projectId;
    private readonly Guid? _id;

    internal SprintEditViewModel(DataService data, Guid projectId, Sprint? sprint, bool start)
    {
        _data = data;
        _projectId = projectId;
        _id = sprint?.Id;
        Heading = sprint is null ? "New sprint" : "Edit sprint";
        SaveText = sprint is null ? "Create" : "Save";
        CanStartNow = sprint is null && SprintList.Active(data.Data, projectId) is null;
        StartNow = CanStartNow && start;
        CanAddEpics = sprint is not { State: SprintState.Completed };
        Epics = [.. ProjectList.Epics(data.Data, projectId).Select(e => (Epic: e, Open: SprintList.OpenTasks(data.Data, e).Count))
            .Where(e => e.Open > 0).Select(e => new EpicPick(e.Epic, e.Open))];
        sprint ??= SprintList.Draft(data.Data, projectId, DashboardViewModel.Today);
        Name = sprint.Name;
        Goal = sprint.Goal ?? "";
        Start = Ui.ToPicker(sprint.Start);
        End = Ui.ToPicker(sprint.End);
    }

    public string Heading { get; }
    public string SaveText { get; }
    public bool CanAddEpics { get; }
    public EpicPick[] Epics { get; }
    public bool HasNoEpics => Epics.Length == 0;
    /// <summary>A new sprint, and no other one is active.</summary>
    public bool CanStartNow { get; }
    public bool StartNow { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial string Goal { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(EndsBeforeStart))]
    public partial DateTimeOffset? Start { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(EndsBeforeStart))]
    public partial DateTimeOffset? End { get; set; }

    public bool EndsBeforeStart => Ui.FromPicker(End) < Ui.FromPicker(Start);

    /// <summary>The form is done (saved or cancelled).</summary>
    public event Action? Closed;
    public event Action<Sprint>? Saved;

    [RelayCommand]
    private void Cancel() => Closed?.Invoke();

    private bool CanSave() => Name.Trim().Length > 0 && Start is not null && End is not null && !EndsBeforeStart;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        var data = _data.Data;
        if (data.Projects.Exists(p => p.Id == _projectId)) // it may be gone after a reload
        {
            var sprint = data.Sprints.Find(s => s.Id == _id);
            if (sprint is null) data.Sprints.Add(sprint = new Sprint { ProjectId = _projectId });
            sprint.Name = Name.Trim();
            sprint.Goal = Goal.Trim() is { Length: > 0 } goal ? goal : null;
            sprint.Start = Ui.FromPicker(Start)!.Value;
            sprint.End = Ui.FromPicker(End)!.Value;
            foreach (var pick in Epics.Where(e => e.IsSelected))
                if (data.Epics.Find(e => e.Id == pick.Id) is { } epic)
                    foreach (var task in SprintList.OpenTasks(data, epic)) DataRules.SetSprint(task, sprint, DateTimeOffset.UtcNow);
            Saved?.Invoke(sprint);
            if (StartNow && SprintList.Active(data, _projectId) is null) DataRules.StartSprint(data, sprint);
            _data.MarkChanged();
        }
        Closed?.Invoke();
    }
}

/// <summary>The Complete sprint form: what happens to the tasks that aren't done.</summary>
public sealed partial class SprintCompleteViewModel : ObservableObject
{
    private enum Target { Planned, New, Backlog }

    private readonly DataService _data;
    private readonly Guid _id;
    private readonly Target[] _targets;

    internal SprintCompleteViewModel(DataService data, Sprint sprint)
    {
        _data = data;
        _id = sprint.Id;
        var totals = ProjectList.Totals(data.Data.Tasks.Where(t => t.SprintId == sprint.Id));
        Heading = $"Complete {sprint.Name}";
        HasOpen = totals.Open > 0;
        Summary = totals.Total == 0 ? "This sprint has no tasks."
            : totals.Open == 0 ? "All tasks are done. They stay in the completed sprint."
            : totals.Done == 0 ? "None of its tasks are done."
            : $"{totals.Done} of {totals.Total} tasks done. Done tasks stay in the completed sprint.";
        Question = totals.Open == 1 ? "Move the task that isn't done to" : $"Move the {totals.Open} tasks that aren't done to";
        var planned = SprintList.NextPlanned(data.Data, sprint.ProjectId);
        var draft = SprintList.Draft(data.Data, sprint.ProjectId, DashboardViewModel.Today);
        _targets = planned is null ? [Target.New, Target.Backlog] : [Target.Planned, Target.New, Target.Backlog];
        Options = [.. _targets.Select(t => t switch
        {
            Target.Planned => Describe(planned!),
            Target.New => $"A new sprint: {Describe(draft)}",
            _ => "The backlog",
        })];

        static string Describe(Sprint s) => $"{s.Name} ({ProjectList.FormatDates(s.Start, s.End)})";
    }

    public string Heading { get; }
    public string Summary { get; }
    public string Question { get; }
    public bool HasOpen { get; }
    public string[] Options { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CompleteCommand))]
    public partial int Selected { get; set; }

    public event Action? Closed;

    [RelayCommand]
    private void Cancel() => Closed?.Invoke();

    private bool CanComplete() => !HasOpen || Selected >= 0;

    [RelayCommand(CanExecute = nameof(CanComplete))]
    private void Complete()
    {
        var data = _data.Data;
        if (data.Sprints.Find(s => s.Id == _id) is { State: SprintState.Active } sprint) // it may have changed in a reload
        {
            Sprint? next = null;
            if (HasOpen && _targets[Selected] == Target.Planned) next = SprintList.NextPlanned(data, sprint.ProjectId);
            else if (HasOpen && _targets[Selected] == Target.New) data.Sprints.Add(next = SprintList.Draft(data, sprint.ProjectId, DashboardViewModel.Today));
            SprintList.Complete(data, sprint, next, DateTimeOffset.UtcNow);
            _data.MarkChanged();
        }
        Closed?.Invoke();
    }
}
