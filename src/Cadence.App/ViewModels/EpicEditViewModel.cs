using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cadence.Core.Model;
using Cadence.Services;

namespace Cadence.ViewModels;

/// <summary>The New epic / Edit epic form.</summary>
public sealed partial class EpicEditViewModel : ObservableObject
{
    private readonly DataService _data;
    private readonly Guid _projectId;
    private readonly Guid? _id;

    internal EpicEditViewModel(DataService data, Guid projectId, Epic? epic)
    {
        _data = data;
        _projectId = projectId;
        _id = epic?.Id;
        Heading = epic is null ? "New epic" : "Edit epic";
        SaveText = epic is null ? "Create" : "Save";
        // A new epic gets the first colour its project doesn't use yet.
        var used = ProjectList.Epics(data.Data, projectId).Select(e => e.Color).ToHashSet();
        Color = epic?.Color ?? Palette.Colors.Select(c => c.Hex).FirstOrDefault(c => !used.Contains(c), Palette.Colors[7].Hex);
        Name = epic?.Name ?? "";
        DueDate = Ui.ToPicker(epic?.DueDate);
    }

    public string Heading { get; }
    public string SaveText { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial DateTimeOffset? DueDate { get; set; }

    [ObservableProperty]
    public partial string Color { get; set; }

    /// <summary>The form is done (saved or cancelled).</summary>
    public event Action? Closed;
    public event Action<Epic>? Saved;

    [RelayCommand]
    private void Cancel() => Closed?.Invoke();

    private bool CanSave() => Name.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        var data = _data.Data;
        if (data.Projects.Exists(p => p.Id == _projectId)) // it may be gone after a reload
        {
            var epic = data.Epics.Find(e => e.Id == _id);
            if (epic is null) ProjectList.Add(data, epic = new Epic { ProjectId = _projectId });
            epic.Name = Name.Trim();
            epic.DueDate = Ui.FromPicker(DueDate);
            epic.Color = Color;
            Saved?.Invoke(epic);
            _data.MarkChanged();
        }
        Closed?.Invoke();
    }
}
