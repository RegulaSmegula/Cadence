using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cadence.Core.Model;
using Cadence.Services;

namespace Cadence.ViewModels;

/// <summary>The planner's "New task…" form: title, project and epic. The task detail has the rest.</summary>
public sealed partial class NewTaskViewModel : ObservableObject
{
    private readonly DataService _data;
    private readonly DateOnly _day;

    internal NewTaskViewModel(DataService data, DateOnly day, string title)
    {
        _data = data;
        _day = day;
        ProjectChoices = [.. ProjectList.InStatus(data.Data, ProjectStatus.Active).Concat(ProjectList.InStatus(data.Data, ProjectStatus.Backlog))
            .Select(p => new Choice(p.Id, p.Name, p.Color))];
        Title = title;
        ProjectIndex = ProjectChoices.Length > 0 ? 0 : -1;
    }

    public string Heading => $"New task on {_day.ToString("dddd d MMMM", CultureInfo.InvariantCulture)}";
    public Choice[] ProjectChoices { get; }
    public bool HasProjects => ProjectChoices.Length > 0;
    public string ProjectPlaceholder => HasProjects ? "Choose a project" : "No projects yet";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Title { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial int ProjectIndex { get; set; } = -1;

    [ObservableProperty]
    public partial Choice[] EpicChoices { get; set; } = [];

    [ObservableProperty]
    public partial int EpicIndex { get; set; } = -1;

    partial void OnProjectIndexChanged(int value)
    {
        if (value < 0) return;
        EpicChoices = [new(null, "No epic"), .. ProjectList.Epics(_data.Data, ProjectChoices[value].Id!.Value).Select(e => new Choice(e.Id, e.Name, e.Color))];
        EpicIndex = 0;
        OnPropertyChanged(nameof(EpicIndex)); // the ComboBox dropped its selection with the old items
    }

    /// <summary>The form is done (saved or cancelled).</summary>
    public event Action? Closed;
    public event Action<Guid>? Created;

    [RelayCommand]
    private void Cancel() => Closed?.Invoke();

    private bool CanSave() => Title.Trim().Length > 0 && ProjectIndex >= 0;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        var data = _data.Data;
        TaskItem? task = null;
        if (data.Projects.Find(p => p.Id == ProjectChoices[ProjectIndex].Id) is { } project) // it may be gone after a reload
        {
            var epicId = EpicIndex > 0 ? EpicChoices[EpicIndex].Id : null;
            var epic = data.Epics.Find(e => e.Id == epicId && e.ProjectId == project.Id);
            task = Planner.AddTask(data, project, epic, Title, _day, DateTimeOffset.UtcNow);
            _data.MarkChanged();
        }
        Closed?.Invoke();
        if (task is not null) Created?.Invoke(task.Id);
    }
}
