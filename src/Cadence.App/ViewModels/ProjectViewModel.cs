using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Cadence.Core;
using Cadence.Core.Logging;
using Cadence.Core.Model;
using Cadence.Services;

namespace Cadence.ViewModels;

/// <summary>An epic and its numbers.</summary>
public partial class EpicViewModel(Guid id) : ObservableObject
{
    public Guid Id { get; } = id;
    public string Name { get; private set; } = "";
    public SolidColorBrush? Brush { get; private set; }
    public string Due { get; private set; } = "";
    public DueState DueState { get; private set; }
    public double Progress { get; private set; }
    public string Percent { get; private set; } = "";
    public string Count { get; private set; } = "";
    public string Time { get; private set; } = "";
    public bool HasDescription { get; private set; }

    internal void Update(DataPayload data, Epic epic, DateOnly today)
    {
        var totals = ProjectList.Totals(data.Tasks.Where(t => t.EpicId == epic.Id));
        Name = epic.Name;
        Brush = Ui.Brush(epic.Color);
        DueState = Planner.DueStateOf(data, epic, today);
        Due = epic.DueDate?.ToString("ddd d MMM yyyy", CultureInfo.InvariantCulture) ?? "No due date";
        Progress = totals.Progress;
        Percent = totals.Progress.ToString("0%", CultureInfo.InvariantCulture);
        Count = totals.Total == 0 ? "No tasks" : $"{totals.Done} of {totals.Total} done";
        Time = totals.TimeText;
        HasDescription = epic.DescriptionMd is not null;
        OnPropertyChanged(string.Empty);
    }

    /// <summary>For Narrator, on the Expander.</summary>
    public string Label => ToString();

    public override string ToString() => $"{Name}, {Due}{(DueState == DueState.Overdue ? ", overdue" : "")}, {Count}{(HasDescription ? ", has a description" : "")}";
}

/// <summary>An epic on the project page: its header, and while it's expanded its description and tasks.</summary>
public sealed partial class ProjectEpicViewModel : EpicViewModel
{
    private readonly ProjectViewModel _owner;

    internal ProjectEpicViewModel(ProjectViewModel owner, Epic epic, MarkdownEditViewModel description, bool isExpanded) : base(epic.Id)
    {
        _owner = owner;
        Description = description;
        _isExpanded = HasOpened = isExpanded;
    }

    private bool _isExpanded;

    /// <summary>Set by the user; remembered.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (value == _isExpanded) return;
            Expand(value);
            _owner.Remember(this);
        }
    }

    /// <summary>Its content is made at the first time, and then kept, also for the collapse animation.</summary>
    [ObservableProperty]
    public partial bool HasOpened { get; set; }

    public MarkdownEditViewModel Description { get; }

    /// <summary>All its tasks, in any sprint or none.</summary>
    public ObservableCollection<TaskRowViewModel> Tasks { get; } = [];

    /// <summary>Not remembered: something opened this epic.</summary>
    internal void Expand(bool value)
    {
        _isExpanded = value;
        if (value) { HasOpened = true; _owner.RefreshTasks(this); }
        OnPropertyChanged(nameof(IsExpanded));
    }

    [RelayCommand]
    private void AddTask() => App.Window.NewTask(_owner.Id, Id);
}

/// <summary>A choice in an epic, project or sprint ComboBox. Id is null for "none" or "all".</summary>
public sealed partial class Choice(Guid? id, string name, string? color = null)
{
    public Guid? Id { get; } = id;
    public string Name { get; } = name;
    public string? Color { get; } = color;
    public SolidColorBrush? Brush { get; } = color is null ? null : Ui.Brush(color);
    public override string ToString() => Name;

    public static bool Same(IReadOnlyList<Choice> a, IReadOnlyList<Choice> b) =>
        a.Count == b.Count && a.Zip(b).All(x => x.First.Id == x.Second.Id && x.First.Name == x.Second.Name && x.First.Color == x.Second.Color);

    public static int IndexOf(IReadOnlyList<Choice> choices, Guid? id)
    {
        for (var i = 0; i < choices.Count; i++) if (choices[i].Id == id) return i;
        return -1;
    }
}

/// <summary>A task in the backlog or under its epic, or the header of an epic in the backlog.</summary>
public sealed partial class TaskRowViewModel(ProjectViewModel owner, bool isHeader, Guid? id) : ObservableObject
{
    public bool IsHeader { get; } = isHeader;
    /// <summary>The task, or a header's epic (null: No epic).</summary>
    public Guid? Id { get; } = id;
    public string Title { get; private set; } = "";
    public SolidColorBrush? Brush { get; private set; }
    /// <summary>Header: open tasks and time. Task: spent / estimate.</summary>
    public string Detail { get; private set; } = "";
    public string Status { get; private set; } = "";
    /// <summary>Its sprint, under an epic; empty in the backlog, where no task has one.</summary>
    public string Sprint { get; private set; } = "";
    /// <summary>Backlog rows have a checkbox.</summary>
    public bool CanSelect { get; private set; }
    public bool IsDone { get; private set; }
    public Priority Priority { get; private set; }
    public bool HasDescription { get; private set; }
    public string SelectName => $"Select {Title}";

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    partial void OnIsSelectedChanged(bool value) => owner.SelectionChanged();

    /// <summary>Header "+": new tasks go into this epic.</summary>
    [RelayCommand]
    private void AddHere() => owner.AddTo(Id);

    internal void UpdateHeader(Epic? epic, List<TaskItem> tasks)
    {
        Title = epic?.Name ?? "No epic";
        Brush = epic is null ? null : Ui.Brush(epic.Color);
        var open = tasks.Count(t => t.Status != TaskItemStatus.Done);
        Detail = $"{open} open";
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private void Open() => App.Window.OpenTask(Id!.Value);

    /// <summary>The tasks its menu is for: on a selected row the whole selection, otherwise that row.</summary>
    internal List<Guid> MenuIds => IsSelected ? owner.SelectedIds : [Id!.Value];

    /// <param name="sprint">What to show as its sprint; null in the backlog.</param>
    internal void UpdateTask(TaskItem task, string? sprint)
    {
        CanSelect = sprint is null;
        Sprint = sprint ?? "";
        Title = task.Title;
        IsDone = task.Status == TaskItemStatus.Done;
        Status = Ui.StatusNames[(int)task.Status];
        Priority = task.Priority;
        HasDescription = task.DescriptionMd is not null;
        Detail = ProjectList.TimeText(task);
        OnPropertyChanged(string.Empty);
    }

    /// <summary>For Narrator: rows aren't in a ListView, which would ask <see cref="ToString"/> itself.</summary>
    public string Label => ToString();

    public override string ToString() => IsHeader ? $"{Title}, {Detail}"
        : string.Join(", ", new[] { Title, Sprint, Status, Priority == Priority.None ? "" : $"{Priority} priority", HasDescription ? "has a description" : "", Detail }.Where(s => s.Length > 0));
}

/// <summary>The project overlay: header, description, backlog and epics; <see cref="SprintsViewModel"/> has the board and the sprints, <see cref="TimeViewModel"/> the time.</summary>
public sealed partial class ProjectViewModel : ObservableObject, IDisposable
{
    private readonly DataService _data;
    private readonly Dictionary<Guid, ProjectEpicViewModel> _epics = [];
    private readonly Dictionary<(bool Header, Guid? Id), TaskRowViewModel> _rows = [];
    private string? _imagePath;

    internal ProjectViewModel(DataService data, TimerViewModel timer, Guid id)
    {
        _data = data;
        Id = id;
        Sprints = new SprintsViewModel(data, timer, id);
        TimeSpent = new TimeViewModel(data, id);
        Description = new(Find()?.DescriptionMd, (text, typing) =>
        {
            if (Find() is not { } project) return;
            project.DescriptionMd = text;
            data.MarkChanged(mergeKey: typing ? $"description {id}" : null);
        });
        Documents = new(data, d => d.ProjectId == id, () => App.Window.NewDocument(id), showLinks: true, limit: 4);
        data.Changed += Refresh;
        Refresh();
    }

    public void Dispose()
    {
        _data.Changed -= Refresh;
        Sprints.Dispose();
    }

    public Guid Id { get; }

    /// <summary>The project doesn't exist any more (deleted, or other data was loaded).</summary>
    public event Action? Gone;

    // ---------------------------------------------------------------- header

    public string Name { get; private set; } = "";
    public BitmapImage? Image { get; private set; }
    public Windows.UI.Color ColorFrom { get; private set; }
    public Windows.UI.Color ColorTo { get; private set; }
    /// <summary><c>Active · 31 Aug – 21 Jan</c></summary>
    public string Subtitle { get; private set; } = "";
    /// <summary><c>42h / 60h</c>: spent / estimate.</summary>
    public string Time { get; private set; } = "";
    public string DoneText { get; private set; } = "";
    public double Progress { get; private set; }

    public MarkdownEditViewModel Description { get; }

    public DocumentsViewModel Documents { get; }

    public SprintsViewModel Sprints { get; }

    public TimeViewModel TimeSpent { get; }

    // ---------------------------------------------------------------- epics

    public ObservableCollection<ProjectEpicViewModel> Epics { get; } = [];

    [ObservableProperty]
    public partial bool HasNoEpics { get; set; }

    internal void MoveEpic(Guid id, Guid? before)
    {
        if (_data.Data.Epics.Find(e => e.Id == id) is not { } epic || id == before) return;
        ProjectList.Move(_data.Data, epic, before);
        _data.MarkChanged();
    }

    /// <summary>Which epics are expanded is kept on this PC, not in the data: it's no edit to undo or sync.</summary>
    internal void Remember(ProjectEpicViewModel epic)
    {
        var open = _data.Machine.OpenEpics;
        if (epic.IsExpanded) open.Add(epic.Id);
        else open.Remove(epic.Id);
        open.RemoveWhere(id => !_data.Data.Epics.Exists(e => e.Id == id));
        SaveMachine();
    }

    internal bool IsCollapsed(string section) => _data.Machine.CollapsedSections.Contains(section);

    internal void Remember(string section, bool isCollapsed)
    {
        if (isCollapsed ? _data.Machine.CollapsedSections.Add(section) : _data.Machine.CollapsedSections.Remove(section)) SaveMachine();
    }

    private void SaveMachine()
    {
        try { _data.Machine.Save(AppPaths.MachineState); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("machine.json could not be saved", e); } // the next one will
    }

    internal void RefreshTasks(ProjectEpicViewModel epic)
    {
        var data = _data.Data;
        var tasks = ProjectList.InEpic(data, epic.Id);
        var known = epic.Tasks.ToDictionary(r => r.Id!.Value);
        Ui.Sync(epic.Tasks, tasks.ConvertAll(t =>
        {
            var row = known.GetValueOrDefault(t.Id) ?? new TaskRowViewModel(this, isHeader: false, t.Id);
            row.UpdateTask(t, data.Sprints.Find(s => s.Id == t.SprintId)?.Name ?? "No sprint");
            return row;
        }));
    }

    // ---------------------------------------------------------------- backlog

    public ObservableCollection<TaskRowViewModel> Backlog { get; } = [];

    [ObservableProperty]
    public partial bool BacklogIsEmpty { get; set; }

    [ObservableProperty]
    public partial string BacklogHint { get; set; } = "";

    /// <summary>All epics, No epic, then the epics.</summary>
    public Choice[] FilterChoices { get; private set; } = [];

    /// <summary>No epic, then the epics: where a new task goes.</summary>
    public Choice[] AddChoices { get; private set; } = [];

    /// <summary>Index in <see cref="FilterChoices"/>; new tasks go to the filtered epic.</summary>
    [ObservableProperty]
    public partial int FilterIndex { get; set; }

    [ObservableProperty]
    public partial int AddIndex { get; set; }

    [ObservableProperty]
    public partial bool ShowDone { get; set; }

    [ObservableProperty]
    public partial string NewTask { get; set; } = "";

    /// <summary>The add field should take focus (a header's "+").</summary>
    public event Action? AddRequested;

    partial void OnFilterIndexChanged(int value)
    {
        if (value < 0) return; // the ComboBox clears its selection while its items are replaced
        if (value > 0) AddIndex = value - 1;
        ClearSelection();
        Refresh();
    }

    partial void OnShowDoneChanged(bool value) => Refresh();

    internal void AddTo(Guid? epic)
    {
        AddIndex = Math.Max(0, Choice.IndexOf(AddChoices, epic));
        AddRequested?.Invoke();
    }

    /// <summary>Enter in the add field; the field stays ready for the next task.</summary>
    internal void AddTask()
    {
        if (Find() is not { } project) return;
        var epicId = AddIndex > 0 && AddIndex < AddChoices.Length ? AddChoices[AddIndex].Id : null;
        if (ProjectList.AddTask(_data.Data, project, _data.Data.Epics.Find(e => e.Id == epicId), NewTask, DateTimeOffset.UtcNow) is null) return;
        NewTask = "";
        _data.MarkChanged();
    }

    // ---------------------------------------------------------------- backlog selection

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(SelectionText))]
    public partial int SelectedCount { get; set; }

    public bool HasSelection => SelectedCount > 0;
    public string SelectionText => $"{SelectedCount} selected";
    internal List<Guid> SelectedIds => [.. Backlog.Where(r => r.IsSelected).Select(r => r.Id!.Value)];

    internal void SelectionChanged() => SelectedCount = Backlog.Count(r => r.IsSelected);

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var row in Backlog) row.IsSelected = false;
    }

    // ---------------------------------------------------------------- refresh

    private Project? Find() => _data.Data.Projects.Find(p => p.Id == Id);

    private void Refresh()
    {
        var data = _data.Data;
        if (Find() is not { } project) { Gone?.Invoke(); return; }

        var totals = ProjectList.Totals(ProjectList.Tasks(data, Id));
        var dates = ProjectList.FormatDates(project.StartDate, project.EndDate);
        Name = project.Name;
        Subtitle = dates.Length > 0 ? $"{project.Status} · {dates}" : $"{project.Status}";
        Time = totals.TimeText;
        DoneText = totals.Total == 0 ? "No tasks" : $"{totals.Done} of {totals.Total} done";
        Progress = totals.Progress;
        (ColorFrom, ColorTo) = ProjectCardViewModel.Gradient(project.Color);
        var path = _data.Store?.AssetPath(project.ImageAsset);
        if (path != _imagePath) Image = ProjectCardViewModel.LoadImage(path, 1600);
        _imagePath = path;
        foreach (var name in (string[])[nameof(Name), nameof(Subtitle), nameof(Time), nameof(DoneText), nameof(Progress), nameof(ColorFrom), nameof(ColorTo), nameof(Image)])
            OnPropertyChanged(name);

        var epics = ProjectList.Epics(data, Id);
        var wanted = new List<ProjectEpicViewModel>();
        foreach (var epic in epics)
        {
            if (!_epics.TryGetValue(epic.Id, out var vm)) _epics[epic.Id] = vm = NewEpic(epic);
            vm.Update(data, epic, DashboardViewModel.Today);
            vm.Description.Refresh(epic.DescriptionMd);
            if (vm.IsExpanded) RefreshTasks(vm);
            wanted.Add(vm);
        }
        Ui.Sync(Epics, wanted);
        HasNoEpics = wanted.Count == 0;

        UpdateChoices(epics);
        UpdateBacklog(data, epics);
        Sprints.Refresh();
        Description.Refresh(project.DescriptionMd);
        Documents.Refresh();
        TimeSpent.Refresh();
    }

    private ProjectEpicViewModel NewEpic(Epic epic)
    {
        var id = epic.Id; // not the epic: an undo replaces it
        return new(this, epic, new(epic.DescriptionMd, (text, typing) =>
        {
            if (_data.Data.Epics.Find(e => e.Id == id) is not { } found) return;
            found.DescriptionMd = text;
            _data.MarkChanged(mergeKey: typing ? $"description {id}" : null);
        }), _data.Machine.OpenEpics.Contains(id));
    }

    private void UpdateChoices(List<Epic> epics)
    {
        Choice[] add = [new(null, "No epic"), .. epics.Select(e => new Choice(e.Id, e.Name, e.Color))];
        if (Choice.Same(add, AddChoices)) return;
        var target = AddIndex > 0 && AddIndex < AddChoices.Length ? AddChoices[AddIndex].Id : null;
        var filter = FilterIndex > 1 && FilterIndex < FilterChoices.Length ? FilterChoices[FilterIndex].Id : null;
        var filterIndex = filter is null ? Math.Clamp(FilterIndex, 0, 1) : Math.Max(0, Array.FindIndex(add, c => c.Id == filter) + 1);
        AddChoices = add;
        FilterChoices = [new Choice(null, "All epics"), .. add];
        OnPropertyChanged(nameof(AddChoices));
        OnPropertyChanged(nameof(FilterChoices));
        // The ComboBoxes dropped their selection with the old items.
        AddIndex = Math.Max(0, Choice.IndexOf(add, target));
        FilterIndex = filterIndex;
        OnPropertyChanged(nameof(AddIndex));
        OnPropertyChanged(nameof(FilterIndex));
    }

    private void UpdateBacklog(DataPayload data, List<Epic> epics)
    {
        var all = ProjectList.Backlog(data, Id);
        var rows = new List<TaskRowViewModel>();
        foreach (var epic in epics.Append<Epic?>(null))
        {
            if (FilterIndex > 0 && FilterChoices[FilterIndex].Id != epic?.Id) continue;
            var tasks = all.Where(t => t.EpicId == epic?.Id).ToList();
            var shown = tasks.Where(t => ShowDone || t.Status != TaskItemStatus.Done).ToList();
            if (shown.Count == 0) continue; // the Epics section has them all
            var header = Row(true, epic?.Id);
            header.UpdateHeader(epic, tasks);
            rows.Add(header);
            foreach (var task in shown)
            {
                var row = Row(false, task.Id);
                row.UpdateTask(task, null);
                rows.Add(row);
            }
        }
        Ui.Sync(Backlog, rows);
        foreach (var key in _rows.Where(r => !rows.Contains(r.Value)).Select(r => r.Key).ToList()) _rows.Remove(key);
        SelectionChanged();
        BacklogIsEmpty = rows.Count == 0;
        BacklogHint = data.Tasks.Exists(t => t.ProjectId == Id) ? "No open tasks here outside the sprints." : "No tasks yet. Type one above and press Enter.";

        TaskRowViewModel Row(bool header, Guid? id) =>
            _rows.TryGetValue((header, id), out var row) ? row : _rows[(header, id)] = new TaskRowViewModel(this, header, id);
    }
}
