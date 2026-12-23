using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Cadence.Core.Model;
using Cadence.Services;

namespace Cadence.ViewModels;

/// <summary>The New project / Edit project form.</summary>
public sealed partial class ProjectEditViewModel : ObservableObject
{
    private readonly DataService _data;
    private readonly Guid? _id;
    private string? _imageAsset;

    internal ProjectEditViewModel(DataService data, Project? project, ProjectStatus status)
    {
        _data = data;
        _id = project?.Id;
        Heading = project is null ? "New project" : "Edit project";
        SaveText = project is null ? "Create" : "Save";
        // A new project gets the first colour that no other project uses.
        var used = data.Data.Projects.Select(p => p.Color).ToHashSet();
        Color = project?.Color ?? Palette.Colors.Select(c => c.Hex).FirstOrDefault(c => !used.Contains(c), Palette.Colors[7].Hex);
        Name = project?.Name ?? "";
        StatusIndex = (int)(project?.Status ?? status);
        StartDate = Ui.ToPicker(project?.StartDate);
        EndDate = Ui.ToPicker(project?.EndDate);
        SetImage(project?.ImageAsset);
    }

    public string Heading { get; }
    public string SaveText { get; }
    public string[] StatusNames { get; } = ["Backlog", "Active", "Done"];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial int StatusIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DatesAreWrong))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial DateTimeOffset? StartDate { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DatesAreWrong))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial DateTimeOffset? EndDate { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ColorFrom), nameof(ColorTo))]
    public partial string Color { get; set; }

    public Windows.UI.Color ColorFrom => ProjectCardViewModel.Gradient(Color).From;
    public Windows.UI.Color ColorTo => ProjectCardViewModel.Gradient(Color).To;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImage))]
    public partial BitmapImage? Image { get; set; }

    public bool HasImage => Image is not null;

    /// <summary>The end is before the start.</summary>
    public bool DatesAreWrong => Ui.FromPicker(EndDate) < Ui.FromPicker(StartDate);

    /// <summary>The form is done (saved or cancelled).</summary>
    public event Action? Closed;

    internal void SetImage(string? asset)
    {
        _imageAsset = asset;
        Image = ProjectCardViewModel.LoadImage(_data.Store?.AssetPath(asset), 440);
    }

    [RelayCommand]
    private void RemoveImage() => SetImage(null);

    [RelayCommand]
    private void Cancel() => Closed?.Invoke();

    private bool CanSave() => Name.Trim().Length > 0 && !DatesAreWrong;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        var data = _data.Data;
        // Looked up again: the data may have been reloaded while the form was open.
        var project = data.Projects.Find(p => p.Id == _id);
        var status = (ProjectStatus)StatusIndex;
        if (project is null)
        {
            project = new Project { Status = status };
            ProjectList.Add(data, project);
        }
        else ProjectList.SetStatus(data, project, status);
        project.Name = Name.Trim();
        project.StartDate = Ui.FromPicker(StartDate);
        project.EndDate = Ui.FromPicker(EndDate);
        project.Color = Color;
        project.ImageAsset = _imageAsset;
        _data.MarkChanged();
        Closed?.Invoke();
    }
}
