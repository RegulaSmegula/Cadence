using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media.Imaging;
using Cadence.Core.Model;
using Cadence.Services;
using Windows.UI;

namespace Cadence.ViewModels;

/// <summary>A project card. Keyed by project id, so a card keeps its view while the data changes.</summary>
public sealed partial class ProjectCardViewModel(Guid id) : ObservableObject
{
    private string? _imagePath;

    public Guid Id { get; } = id;
    public string Name { get; private set; } = "";
    public BitmapImage? Image { get; private set; }
    /// <summary>The gradient shown where there is no image.</summary>
    public Color ColorFrom { get; private set; }
    public Color ColorTo { get; private set; }
    public string Dates { get; private set; } = "";
    /// <summary>Done / total tasks.</summary>
    public string Count { get; private set; } = "";
    public string CountTip { get; private set; } = "";
    public double Progress { get; private set; }

    internal void Update(DataService data, Project project)
    {
        var totals = ProjectList.Totals(ProjectList.Tasks(data.Data, project.Id));
        Name = project.Name;
        Dates = ProjectList.FormatDates(project.StartDate, project.EndDate);
        Count = totals.Total == 0 ? "No tasks" : $"{totals.Done}/{totals.Total}";
        CountTip = $"{totals.Done} of {totals.Total} tasks done";
        Progress = totals.Progress;
        (ColorFrom, ColorTo) = Gradient(project.Color);
        var path = data.Store?.AssetPath(project.ImageAsset);
        if (path != _imagePath) Image = LoadImage(path, 360);
        _imagePath = path;
        OnPropertyChanged(string.Empty);
    }

    /// <summary>The project's colour to a darker shade of it.</summary>
    internal static (Color From, Color To) Gradient(string hex)
    {
        var c = Ui.Color(hex);
        return (c, Color.FromArgb(255, (byte)(c.R * 0.5), (byte)(c.G * 0.5), (byte)(c.B * 0.5)));
    }

    /// <summary>Decoded at about the width it's shown at.</summary>
    internal static BitmapImage? LoadImage(string? path, int width) => path is null ? null
        : new BitmapImage { DecodePixelType = DecodePixelType.Logical, DecodePixelWidth = width, UriSource = new Uri(path) };

    /// <summary>The card's name for Narrator and UI automation.</summary>
    public override string ToString() => string.Join(", ", new[] { Name, Dates, CountTip }.Where(s => s.Length > 0));
}

/// <summary>The projects band: one status tab at a time.</summary>
public sealed partial class ProjectsViewModel : ObservableObject
{
    private readonly DataService _data;
    private readonly Dictionary<Guid, ProjectCardViewModel> _cards = [];

    internal ProjectsViewModel(DataService data)
    {
        _data = data;
        data.Changed += Refresh;
        Refresh();
    }

    /// <summary>The cards of the selected tab. The GridView moves cards in it while reordering; see <see cref="SaveOrder"/>.</summary>
    public ObservableCollection<ProjectCardViewModel> Cards { get; } = [];

    [ObservableProperty]
    public partial ProjectStatus Tab { get; set; } = ProjectStatus.Active;

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    [ObservableProperty]
    public partial string Hint { get; set; } = "";

    partial void OnTabChanged(ProjectStatus value) => Refresh();

    private void Refresh()
    {
        var data = _data.Data;
        var wanted = new List<ProjectCardViewModel>();
        foreach (var project in ProjectList.InStatus(data, Tab))
        {
            if (!_cards.TryGetValue(project.Id, out var card)) _cards[project.Id] = card = new ProjectCardViewModel(project.Id);
            card.Update(_data, project);
            wanted.Add(card);
        }
        Ui.Sync(Cards, wanted);
        foreach (var id in _cards.Keys.Where(id => !data.Projects.Any(p => p.Id == id)).ToList()) _cards.Remove(id);
        IsEmpty = wanted.Count == 0;
        Hint = Tab switch
        {
            ProjectStatus.Backlog => "No projects in the backlog",
            ProjectStatus.Done => "No finished projects yet",
            _ => data.Projects.Count == 0 ? "No projects yet" : "No active projects",
        };
    }

    /// <summary>After a drag: the order of the cards becomes the projects' order.</summary>
    internal void SaveOrder()
    {
        for (var i = 0; i < Cards.Count; i++)
            if (_data.Data.Projects.Find(p => p.Id == Cards[i].Id) is { } project) project.SortOrder = i;
        _data.MarkChanged();
    }
}
