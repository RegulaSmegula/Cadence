using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cadence.Core.Model;
using Cadence.Services;

namespace Cadence.ViewModels;

/// <summary>A step in a task's checklist.</summary>
public sealed partial class ChecklistEntryViewModel(TaskDetailViewModel owner, ChecklistEntry entry) : ObservableObject
{
    internal ChecklistEntry Entry { get; } = entry;
    public string CheckName => $"Done: {Text}";

    public string Text
    {
        get => Entry.Text;
        set
        {
            if (value == Entry.Text) return;
            owner.Change(() => Entry.Text = value, $"step {Entry.Id}");
            OnPropertyChanged(nameof(CheckName));
        }
    }

    public bool IsDone
    {
        get => Entry.IsDone;
        set
        {
            if (value == Entry.IsDone) return;
            owner.Change(() => Entry.IsDone = value);
            OnPropertyChanged();
        }
    }

    [RelayCommand]
    internal void Remove() => owner.Remove(this);
}

/// <summary>A link of a task.</summary>
public sealed partial class TaskLinkViewModel(TaskDetailViewModel owner, TaskLink link)
{
    internal TaskLink Link { get; } = link;
    public string Text => string.IsNullOrEmpty(Link.Label) ? Link.Url : Link.Label;
    /// <summary>Null (a dead link) unless it's a web or mail address.</summary>
    public Uri? Uri { get; } = Markdown.SafeLink(link.Url);
    public string Tip => Uri?.AbsoluteUri ?? Link.Url;

    [RelayCommand]
    private void Remove() => owner.Remove(this);
}

/// <summary>
/// The task detail. Every edit goes into the data at once; there is no Save. For a quick item only
/// the title, start time, day and "Move to project" are shown.
/// </summary>
public sealed partial class TaskDetailViewModel : ObservableObject, IDisposable
{
    private readonly DataService _data;
    private readonly TimerViewModel _timer;
    private TaskItem _task;
    private bool _wasProject;
    private string _title = "";
    private string _description = "";

    internal TaskDetailViewModel(DataService data, TimerViewModel timer, TaskItem task)
    {
        _data = data;
        _timer = timer;
        _task = task;
        _wasProject = IsProject;
        Load();
        data.Changed += Refresh;
        timer.Ticked += OnTick;
        Refresh();
        IsEditingDescription = false;
    }

    public void Dispose()
    {
        _data.Changed -= Refresh;
        _timer.Ticked -= OnTick;
    }

    internal Guid Id => _task.Id;

    /// <summary>The task was deleted, or other data without it was loaded.</summary>
    public event Action? Gone;

    /// <summary>The quick item is a project task now, or the other way round (undo): other fields apply.</summary>
    public event Action? Converted;

    public bool IsProject => _task.Kind == TaskKind.Project;
    public bool IsQuick => !IsProject;

    /// <summary>Applies an edit to the task. Edits in a row with the same <paramref name="mergeKey"/> (typing) are one step for undo.</summary>
    internal void Change(Action change, string? mergeKey = null)
    {
        change();
        _task.UpdatedAt = DateTimeOffset.UtcNow;
        _data.MarkChanged(mergeKey: mergeKey); // raises Changed, which refreshes this
    }

    // ---------------------------------------------------------------- texts: what was typed stays as it is

    public string Title
    {
        get => _title;
        set
        {
            if (value == _title) return;
            _title = value;
            if (value.Trim() is { Length: > 0 } title && title != _task.Title) Change(() => _task.Title = title, $"title {Id}"); // blank keeps the old one
        }
    }

    /// <summary>Back to the saved title when the field was left blank.</summary>
    internal void EndTitleEdit()
    {
        _title = _task.Title;
        OnPropertyChanged(nameof(Title));
    }

    public string Description
    {
        get => _description;
        set => SetDescription(value, $"description {Id}");
    }

    private void SetDescription(string value, string? mergeKey)
    {
        if (value == _description) return;
        _description = value;
        Change(() => _task.DescriptionMd = string.IsNullOrWhiteSpace(value) ? null : value.ReplaceLineEndings("\n"), mergeKey);
    }

    public bool HasDescription => !string.IsNullOrWhiteSpace(_description);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DescriptionButton), nameof(ShowRendered), nameof(ShowDescriptionHint))]
    public partial bool IsEditingDescription { get; set; }

    public string DescriptionButton => IsEditingDescription ? "Done" : "Edit";
    public bool ShowRendered => !IsEditingDescription && HasDescription;
    public bool ShowDescriptionHint => !IsEditingDescription && !HasDescription;

    internal void ToggleDescriptionCheck(int line) => SetDescription(Markdown.ToggleCheck(_description, line), null);

    // ---------------------------------------------------------------- choices

    public Choice[] ProjectChoices { get; private set; } = [];
    public Choice[] EpicChoices { get; private set; } = [];
    public Choice[] SprintChoices { get; private set; } = [];
    public string[] StatusNames => Ui.StatusNames;
    public string[] PriorityNames { get; } = Enum.GetNames<Priority>();
    public bool HasProjects => ProjectChoices.Length > 0;
    public string ProjectPlaceholder => HasProjects ? "Choose a project" : "No projects yet";

    // The setters ignore -1: a ComboBox reports it while its items are replaced.

    public int ProjectIndex
    {
        get => Choice.IndexOf(ProjectChoices, _task.ProjectId is { } id ? id : Guid.Empty);
        set
        {
            if (value < 0 || value == ProjectIndex || _data.Data.Projects.Find(p => p.Id == ProjectChoices[value].Id) is not { } project) return;
            var convert = IsQuick;
            Change(() =>
            {
                var now = DateTimeOffset.UtcNow;
                var order = ProjectList.NextTaskOrder(_data.Data, project.Id);
                if (convert) DataRules.ConvertToProjectTask(_task, project, now);
                else DataRules.SetProject(_data.Data, _task, project, now);
                _task.SortOrder = order;
                if (convert) Planner.Schedule(_data.Data, _task, _task.ScheduledDate, null, now); // at the end of its day in the planner
            });
        }
    }

    public int EpicIndex
    {
        get => Choice.IndexOf(EpicChoices, _task.EpicId);
        set
        {
            if (value < 0 || value == EpicIndex) return;
            SetEpic(_data.Data.Epics.Find(e => e.Id == EpicChoices[value].Id));
        }
    }

    /// <summary>Also for an epic that was just created here.</summary>
    internal void SetEpic(Epic? epic)
    {
        if (epic is null || epic.ProjectId == _task.ProjectId) Change(() => DataRules.SetEpic(_task, epic, DateTimeOffset.UtcNow));
    }

    internal Guid? ProjectId => _task.ProjectId;

    public int SprintIndex
    {
        get => Choice.IndexOf(SprintChoices, _task.SprintId);
        set
        {
            if (value < 0 || value == SprintIndex) return;
            Change(() => DataRules.SetSprint(_task, _data.Data.Sprints.Find(s => s.Id == SprintChoices[value].Id), DateTimeOffset.UtcNow));
        }
    }

    public int StatusIndex
    {
        get => (int)_task.Status;
        set { if (value >= 0 && value != StatusIndex) Change(() => ProjectList.SetStatus(_data.Data, _task, (TaskItemStatus)value, DateTimeOffset.UtcNow)); }
    }

    public int PriorityIndex
    {
        get => (int)_task.Priority;
        set { if (value >= 0 && value != PriorityIndex) Change(() => _task.Priority = (Priority)value); }
    }

    // ---------------------------------------------------------------- days and hours

    public DateTimeOffset? ScheduledDay
    {
        get => Ui.ToPicker(_task.ScheduledDate);
        set
        {
            var day = Ui.FromPicker(value);
            if (day == _task.ScheduledDate) return;
            if (IsProject) Change(() => Planner.Schedule(_data.Data, _task, day, null, DateTimeOffset.UtcNow));
            else if (day is { } d) Change(() => QuickList.Move(_data.Data, _task, d, null, int.MaxValue, DateTimeOffset.UtcNow)); // out of its group, to the end of that day
            else OnPropertyChanged(); // a quick item always has a day
        }
    }

    public DateTimeOffset? DueDay
    {
        get => Ui.ToPicker(_task.DueDate);
        set { if (Ui.FromPicker(value) != _task.DueDate) Change(() => _task.DueDate = Ui.FromPicker(value)); }
    }

    public TimeSpan? StartTime
    {
        get => _task.StartTime?.ToTimeSpan();
        set { if (value != StartTime) Change(() => QuickList.SetStartTime(_task, value is { } t ? TimeOnly.FromTimeSpan(t) : null, DateTimeOffset.UtcNow)); }
    }

    public bool HasStartTime => _task.StartTime is not null;

    [RelayCommand]
    private void ClearStartTime() => StartTime = null;

    /// <summary>NaN: an empty NumberBox.</summary>
    public double Estimate
    {
        get => _task.EstimateHours ?? double.NaN;
        set { if (!value.Equals(Estimate)) Change(() => _task.EstimateHours = double.IsNaN(value) ? null : value); }
    }

    /// <summary>
    /// The total of the time log; a change becomes a manual adjustment. Rounded, so only a real edit counts as one.
    /// A running timer isn't in it: its time is on the timer button, and is added when it stops.
    /// </summary>
    public double TimeSpent
    {
        get => Math.Round(ProjectList.SpentHours(_task), 2);
        set
        {
            if (value.Equals(TimeSpent)) return;
            Change(() => ProjectList.SetSpentHours(_task, double.IsNaN(value) ? 0 : value, DateTimeOffset.UtcNow));
        }
    }

    // ---------------------------------------------------------------- timer and time log

    public bool IsRunning => _timer.TaskId == Id;
    /// <summary>Start timer, or Stop with the running time.</summary>
    public string TimerText => IsRunning ? $"Stop · {_timer.ElapsedLong}" : "Start timer";
    public string TimerGlyph => IsRunning ? "\uE73B" : "\uE768";

    [RelayCommand]
    private void ToggleTimer() => _timer.Toggle(Id);

    private void OnTick()
    {
        if (IsRunning) OnPropertyChanged(nameof(TimerText));
    }

    /// <summary>Newest first.</summary>
    public ObservableCollection<SessionRow> Sessions { get; } = [];
    public bool HasNoSessions => Sessions.Count == 0;

    /// <summary>Explains the total when it isn't just the sessions: <c>Total adjusted by +30m</c>.</summary>
    public string AdjustmentText => _task.ManualAdjustmentMinutes == 0 ? ""
        : $"Total adjusted by {(_task.ManualAdjustmentMinutes < 0 ? "−" : "+")}{TaskTimer.Format(TimeSpan.FromMinutes(Math.Abs(_task.ManualAdjustmentMinutes)))}";

    /// <summary>The fields for a session of the log; null: a new one.</summary>
    internal SessionEditViewModel EditSession(Guid? id) => new(FindSession(id), (start, end) =>
        Change(() => TaskTimer.SetSession(_task, FindSession(id), start, end, DateTimeOffset.UtcNow)));

    internal void DeleteSession(Guid id) => Change(() => _task.Sessions.RemoveAll(s => s.Id == id));

    private TimeSession? FindSession(Guid? id) => _task.Sessions.Find(s => s.Id == id);

    // ---------------------------------------------------------------- tags

    public ObservableCollection<string> Tags { get; } = [];

    /// <summary>Tags in use elsewhere that contain the text.</summary>
    internal List<string> SuggestTags(string text) =>
        [.. ProjectList.Tags(_data.Data).Where(t => !HasTag(t) && t.Contains(text.Trim(), StringComparison.CurrentCultureIgnoreCase))];

    private bool HasTag(string tag) => _task.Tags.Contains(tag, StringComparer.CurrentCultureIgnoreCase);

    internal void AddTag(string text)
    {
        var tag = text.Trim();
        if (tag.Length == 0 || HasTag(tag)) return;
        tag = ProjectList.Tags(_data.Data).Find(t => t.Equals(tag, StringComparison.CurrentCultureIgnoreCase)) ?? tag; // one spelling
        Tags.Add(tag);
        Change(() => _task.Tags.Add(tag));
    }

    internal void RemoveTag(string tag)
    {
        Tags.Remove(tag);
        Change(() => _task.Tags.Remove(tag));
    }

    // ---------------------------------------------------------------- checklist

    public ObservableCollection<ChecklistEntryViewModel> Checklist { get; } = [];

    /// <summary><c>1 of 3</c>.</summary>
    public string ChecklistProgress => _task.Checklist.Count == 0 ? "" : $"{_task.Checklist.Count(c => c.IsDone)} of {_task.Checklist.Count}";

    [ObservableProperty]
    public partial string NewStep { get; set; } = "";

    internal void AddStep()
    {
        if (NewStep.Trim() is not { Length: > 0 } text) return;
        NewStep = "";
        var entry = new ChecklistEntry { Text = text };
        Checklist.Add(new ChecklistEntryViewModel(this, entry));
        Change(() => _task.Checklist.Add(entry));
    }

    internal void Remove(ChecklistEntryViewModel step)
    {
        if (!Checklist.Remove(step)) return;
        Change(() => _task.Checklist.Remove(step.Entry));
    }

    // ---------------------------------------------------------------- links

    public ObservableCollection<TaskLinkViewModel> Links { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddLinkCommand))]
    public partial string NewUrl { get; set; } = "";

    [ObservableProperty]
    public partial string NewLabel { get; set; } = "";

    private bool CanAddLink() => Markdown.SafeLink(NewUrl) is not null;

    [RelayCommand(CanExecute = nameof(CanAddLink))]
    private void AddLink()
    {
        var link = new TaskLink { Url = NewUrl.Trim(), Label = NewLabel.Trim() is { Length: > 0 } label ? label : null };
        NewUrl = NewLabel = "";
        Links.Add(new TaskLinkViewModel(this, link));
        Change(() => _task.Links.Add(link));
    }

    internal void Remove(TaskLinkViewModel link)
    {
        Links.Remove(link);
        Change(() => _task.Links.Remove(link.Link));
    }

    // ---------------------------------------------------------------- refresh

    public string Stamps => $"Created {Stamp(_task.CreatedAt)} · Updated {Stamp(_task.UpdatedAt)}";

    private static string Stamp(DateTimeOffset at) => at.ToLocalTime().ToString("d MMM yyyy, H:mm", CultureInfo.InvariantCulture);

    /// <summary>Everything that is edited in place, from a task object that is new here.</summary>
    private void Load()
    {
        _title = _task.Title;
        _description = _task.DescriptionMd ?? "";
        Tags.Clear();
        foreach (var tag in _task.Tags) Tags.Add(tag);
        Checklist.Clear();
        foreach (var entry in _task.Checklist) Checklist.Add(new ChecklistEntryViewModel(this, entry));
        Links.Clear();
        foreach (var link in _task.Links) Links.Add(new TaskLinkViewModel(this, link));
    }

    private void Refresh()
    {
        var data = _data.Data;
        if (data.Tasks.Find(t => t.Id == Id) is not { } task) { Gone?.Invoke(); return; }
        if (task != _task)
        {
            _task = task; // reloaded from disk
            Load();
        }
        if (IsProject != _wasProject)
        {
            _wasProject = IsProject;
            Converted?.Invoke();
        }
        Choice[] projects = [.. data.Projects.OrderBy(p => p.Status switch { ProjectStatus.Active => 0, ProjectStatus.Backlog => 1, _ => 2 })
            .ThenBy(p => p.SortOrder).Select(p => new Choice(p.Id, p.Name, p.Color))];
        Choice[] epics = _task.ProjectId is { } id
            ? [new(null, "No epic"), .. ProjectList.Epics(data, id).Select(e => new Choice(e.Id, e.Name, e.Color))] : [];
        Choice[] sprints = [new(null, "Backlog"), .. data.Sprints
            .Where(s => s.ProjectId == _task.ProjectId && (s.State != SprintState.Completed || s.Id == _task.SprintId))
            .OrderBy(s => s.Start).Select(s => new Choice(s.Id, s.Name))];
        if (!Choice.Same(projects, ProjectChoices)) ProjectChoices = projects;
        if (!Choice.Same(epics, EpicChoices)) EpicChoices = epics;
        if (!Choice.Same(sprints, SprintChoices)) SprintChoices = sprints;
        var sessions = _task.Sessions.OrderByDescending(s => s.Start).Select(SessionRow.From).ToList();
        if (!Sessions.SequenceEqual(sessions))
        {
            Sessions.Clear();
            foreach (var session in sessions) Sessions.Add(session);
        }
        OnPropertyChanged(string.Empty);
    }
}
