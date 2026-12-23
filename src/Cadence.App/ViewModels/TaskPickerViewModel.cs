using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Cadence.Core.Model;
using Cadence.Services;

namespace Cadence.ViewModels;

public enum PickerRowKind { Project, Epic, Task }

/// <summary>A row of the planner's "+" picker: a project or epic header, or a task.</summary>
public sealed partial class PickerRowViewModel(PickerRowKind kind, Guid id) : ObservableObject
{
    public PickerRowKind Kind { get; } = kind;
    public Guid Id { get; } = id;
    public string Title { get; private set; } = "";
    /// <summary>Of the project or epic; null for "No epic" and tasks.</summary>
    public string? Color { get; private set; }
    /// <summary>Spent / estimate.</summary>
    public string Time { get; private set; } = "";
    public bool HasDescription { get; private set; }
    /// <summary>The other day the task is planned on.</summary>
    public string Day { get; private set; } = "";
    /// <summary>The task is on the picker's day.</summary>
    public bool IsHere { get; private set; }

    internal void Update(string title, string? color)
    {
        Title = title;
        Color = color;
        OnPropertyChanged(string.Empty);
    }

    internal void Update(TaskItem task, DateOnly day)
    {
        Title = task.Title;
        Time = ProjectList.TimeText(task);
        HasDescription = task.DescriptionMd is not null;
        IsHere = task.ScheduledDate == day;
        Day = IsHere ? "" : task.ScheduledDate?.ToString("ddd d MMM", CultureInfo.InvariantCulture) ?? "";
        OnPropertyChanged(string.Empty);
    }

    public override string ToString() => Kind != PickerRowKind.Task ? Title
        : $"{Title}{(HasDescription ? ", has a description" : "")}{(IsHere ? ", planned on this day" : Day.Length > 0 ? $", planned on {Day}" : "")}";
}

/// <summary>The planner's "+" picker: tasks from the active sprints, to put on one day.</summary>
public sealed partial class TaskPickerViewModel : ObservableObject, IDisposable
{
    private readonly DataService _data;
    private readonly Dictionary<(PickerRowKind, Guid), PickerRowViewModel> _rows = [];

    internal TaskPickerViewModel(DataService data, DateOnly day)
    {
        _data = data;
        Day = day;
        data.Changed += Refresh;
        Refresh();
    }

    public void Dispose() => _data.Changed -= Refresh;

    public DateOnly Day { get; }

    public string Heading => $"Add to {Day.ToString("dddd d MMMM", CultureInfo.InvariantCulture)}";

    public ObservableCollection<PickerRowViewModel> Rows { get; } = [];

    /// <summary>Why the list is empty.</summary>
    [ObservableProperty]
    public partial string Hint { get; set; } = "";

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    partial void OnSearchChanged(string value) => Refresh();

    /// <summary>Puts the task on this day (also from another one), or takes it off again.</summary>
    internal void Toggle(PickerRowViewModel row)
    {
        if (row.Kind != PickerRowKind.Task || _data.Data.Tasks.Find(t => t.Id == row.Id) is not { } task) return;
        Planner.Schedule(_data.Data, task, row.IsHere ? null : Day, null, DateTimeOffset.UtcNow);
        _data.MarkChanged();
    }

    /// <summary>Enter in the search box: a task with exactly that title goes on this day (and stays if it's there already). False: there is none.</summary>
    internal bool PlanTyped()
    {
        if (Planner.PickableNamed(_data.Data, Search) is not { } task) return false;
        if (task.ScheduledDate == Day) return true;
        Planner.Schedule(_data.Data, task, Day, null, DateTimeOffset.UtcNow);
        _data.MarkChanged();
        return true;
    }

    private void Refresh()
    {
        var projects = Planner.Pickable(_data.Data);
        var search = Search.Trim();
        var wanted = new List<PickerRowViewModel>();
        foreach (var (project, epics) in projects)
        {
            var headed = false;
            foreach (var (epic, all) in epics)
            {
                // The name of a project or epic finds all of its tasks.
                var tasks = Matches(project.Name) || (epic is not null && Matches(epic.Name)) ? all : all.Where(t => Matches(t.Title)).ToList();
                if (tasks.Count == 0) continue;
                if (!headed) Row(PickerRowKind.Project, project.Id).Update(project.Name, project.Color);
                headed = true;
                Row(PickerRowKind.Epic, epic?.Id ?? project.Id).Update(epic?.Name ?? "No epic", epic?.Color);
                foreach (var task in tasks) Row(PickerRowKind.Task, task.Id).Update(task, Day);
            }
        }
        Ui.Sync(Rows, wanted);
        Hint = wanted.Count > 0 ? "" : projects.Count > 0 ? "No tasks found." : "No open tasks in a running sprint. Start a sprint in a project, or make a new task here.";

        bool Matches(string text) => text.Contains(search, StringComparison.CurrentCultureIgnoreCase);

        PickerRowViewModel Row(PickerRowKind kind, Guid id)
        {
            if (!_rows.TryGetValue((kind, id), out var row)) _rows[(kind, id)] = row = new PickerRowViewModel(kind, id);
            wanted.Add(row);
            return row;
        }
    }
}
