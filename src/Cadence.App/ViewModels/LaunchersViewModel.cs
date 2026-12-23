using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Cadence.Core.Model;
using Cadence.Services;

namespace Cadence.ViewModels;

/// <summary>A launcher tile, or the "+" tile (id null). Also the preview in the form.</summary>
public sealed partial class LauncherTileViewModel(Guid? id) : ObservableObject
{
    private string? _imagePath;

    public Guid? Id { get; } = id;
    public bool IsAdd => Id is null;
    public string Title { get; private set; } = "";
    public BitmapImage? Image { get; private set; }
    /// <summary>The title's first letter, where there is no icon.</summary>
    public string Letter { get; private set; } = "";
    public bool ShowLetter => !IsAdd && Image is null;
    public string Tip { get; private set; } = "Add a link or app";
    /// <summary>A missing target is dimmed.</summary>
    public double Opacity { get; private set; } = 1;

    internal void Update(Launcher launcher, string? imagePath, bool missing)
    {
        if (imagePath != _imagePath) Image = ProjectCardViewModel.LoadImage(imagePath, 24);
        _imagePath = imagePath;
        Opacity = missing ? 0.4 : 1;
        Tip = missing ? $"{launcher.Title}\n⚠ Not found on this PC: {launcher.Target}" : launcher.Title;
        Show(launcher.Title, Image);
    }

    internal void Show(string title, BitmapImage? image)
    {
        Title = title;
        Image = image;
        Letter = title.Trim() is { Length: > 0 } t ? System.Globalization.StringInfo.GetNextTextElement(t).ToUpperInvariant() : "?";
        OnPropertyChanged(string.Empty);
    }

    /// <summary>The tile's name for Narrator and UI automation.</summary>
    public override string ToString() => IsAdd ? Tip : Opacity < 1 ? $"{Title}, not found on this PC" : Title;
}

/// <summary>The launcher: its tiles in order, then "+".</summary>
public sealed partial class LaunchersViewModel : ObservableObject
{
    private readonly DataService _data;
    private readonly Dictionary<Guid, LauncherTileViewModel> _tiles = [];
    private readonly LauncherTileViewModel _add = new(null);
    /// <summary>Path targets that were looked at, and whether they are missing on this PC.</summary>
    private Dictionary<string, bool> _missing = [];

    internal LaunchersViewModel(DataService data)
    {
        _data = data;
        data.Changed += Refresh;
        Refresh();
    }

    /// <summary>The GridView moves tiles in it while reordering; see <see cref="SaveOrder"/>.</summary>
    public ObservableCollection<LauncherTileViewModel> Tiles { get; } = [];

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    private void Refresh()
    {
        var data = _data.Data;
        var wanted = new List<LauncherTileViewModel>();
        foreach (var launcher in LauncherList.Ordered(data))
        {
            if (!_tiles.TryGetValue(launcher.Id, out var tile)) _tiles[launcher.Id] = tile = new LauncherTileViewModel(launcher.Id);
            tile.Update(launcher, _data.Store?.AssetPath(launcher.IconAsset), launcher.Kind == LauncherKind.Path && _missing.GetValueOrDefault(launcher.Target));
            wanted.Add(tile);
        }
        IsEmpty = wanted.Count == 0;
        wanted.Add(_add);
        Ui.Sync(Tiles, wanted);
        foreach (var id in _tiles.Keys.Where(id => !data.Launchers.Any(l => l.Id == id)).ToList()) _tiles.Remove(id);
        if (Paths().Any(p => !_missing.ContainsKey(p))) CheckTargets();
    }

    private IEnumerable<string> Paths() => _data.Data.Launchers.Where(l => l.Kind == LauncherKind.Path).Select(l => l.Target).Distinct();

    /// <summary>Looks which files, folders and apps are on this PC (after a new target, and when the window is activated).</summary>
    internal async void CheckTargets()
    {
        var paths = Paths().ToList();
        if (paths.Count == 0) return;
        foreach (var path in paths) _missing.TryAdd(path, false); // being checked
        var found = await Task.Run(() => paths.ToDictionary(p => p, p => !LauncherStart.Exists(p)));
        if (found.All(f => _missing.GetValueOrDefault(f.Key) == f.Value)) return;
        foreach (var (path, missing) in found) _missing[path] = missing;
        Refresh();
    }

    internal async Task OpenAsync(Guid id)
    {
        if (_data.Data.Launchers.Find(l => l.Id == id) is not { } launcher) return;
        if (await LauncherStart.OpenAsync(launcher.Kind, launcher.Target)) return;
        App.Window.ViewModel.Show(new Notice
        {
            Key = "launcher",
            Title = $"Couldn't open {launcher.Title}",
            Message = launcher.Kind == LauncherKind.Path ? $"{launcher.Target} isn't on this PC, or Windows can't open it." : $"Windows has no app for {launcher.Target}.",
            Severity = InfoBarSeverity.Warning,
        }, TimeSpan.FromSeconds(8));
        CheckTargets();
    }

    /// <summary>After a drag: the order of the tiles becomes the launchers' order ("+" goes back to the end).</summary>
    internal void SaveOrder()
    {
        LauncherList.Reorder(_data.Data, [.. Tiles.Select(t => t.Id).OfType<Guid>()]);
        _data.MarkChanged();
    }
}
