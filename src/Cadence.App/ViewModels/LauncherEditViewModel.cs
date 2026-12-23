using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Cadence.Core.Logging;
using Cadence.Core.Model;
using Cadence.Services;

namespace Cadence.ViewModels;

/// <summary>
/// The Add / Edit form of a launcher. The title and icon are looked up while the target is typed. Saving
/// doesn't wait for that: what is found later still goes into the saved launcher.
/// </summary>
public sealed partial class LauncherEditViewModel : ObservableObject
{
    private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(800);

    private readonly DataService _data;
    private readonly Guid? _id;
    private Guid? _savedId;
    private CancellationTokenSource? _lookup;
    /// <summary>The target that the title and icon were looked up for.</summary>
    private (LauncherKind Kind, string Target)? _lookedUp;
    /// <summary>The title is the user's own; a lookup leaves it alone.</summary>
    private bool _ownTitle;
    private bool _settingTitle;
    /// <summary>The icon: a stored one, or new bytes that are stored when the launcher is saved.</summary>
    private string? _asset;
    private byte[]? _icon;
    private BitmapImage? _image;

    internal LauncherEditViewModel(DataService data, Launcher? launcher)
    {
        _data = data;
        _id = launcher?.Id;
        Heading = launcher is null ? "Add to launcher" : "Edit launcher";
        SaveText = launcher is null ? "Add" : "Save";
        if (launcher is not null)
        {
            _lookedUp = launcher.IconAsset is null ? null : (launcher.Kind, launcher.Target);
            _ownTitle = true;
            _asset = launcher.IconAsset;
            _image = ProjectCardViewModel.LoadImage(data.Store?.AssetPath(_asset), 24);
            IsCustomIcon = launcher.IconMode == IconMode.Custom;
            Title = launcher.Title;
            Target = launcher.Target;
        }
        ShowPreview();
    }

    public string Heading { get; }
    public string SaveText { get; }
    /// <summary>The tile as it will look.</summary>
    public LauncherTileViewModel Preview { get; } = new(Guid.Empty);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TargetIsWrong))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string Target { get; set; } = "";

    [ObservableProperty]
    public partial string Title { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IconHint))]
    public partial bool IsCustomIcon { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IconHint))]
    public partial bool IsLooking { get; set; }

    public bool TargetIsWrong => Target.Trim().Length > 0 && LauncherList.ParseTarget(Target) is null;

    public string IconHint => IsCustomIcon ? "Your own image"
        : IsLooking ? "Looking for the icon…"
        : _image is not null ? "Found automatically"
        : _lookedUp is not null ? "No icon found, so the tile shows the first letter"
        : "Found automatically from the target";

    /// <summary>The form is done (saved or cancelled).</summary>
    public event Action? Closed;

    partial void OnTitleChanged(string value)
    {
        if (!_settingTitle) _ownTitle = value.Trim().Length > 0; // an emptied title is filled in again
        ShowPreview();
    }

    partial void OnTargetChanged(string value) => LookUp(TypingPause);

    private async void LookUp(TimeSpan pause)
    {
        _lookup?.Cancel();
        IsLooking = false;
        if (LauncherList.ParseTarget(Target) is not { } target || target == _lookedUp) return;
        var lookup = _lookup = new CancellationTokenSource();
        try
        {
            await Task.Delay(pause, lookup.Token);
            IsLooking = true;
            if (!IsCustomIcon) SetIcon(null, null, null); // it belonged to the previous target
            var (title, icon) = await LauncherIcons.FindAsync(target.Kind, target.Target, lookup.Token);
            var image = icon is null ? null : await DecodeAsync(icon);
            if (lookup.IsCancellationRequested) return;
            _lookedUp = target;
            IsLooking = false;
            if (!_ownTitle) SetTitle(title);
            if (!IsCustomIcon) SetIcon(null, icon, image);
            if (_savedId is { } id && _data.Data.Launchers.Find(l => l.Id == id) is { } saved && saved.Target == target.Target)
            {
                Apply(saved);
                _data.MarkChanged(undo: false); // part of the add or edit, not a step of its own
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            // Never let a strange site or file take the app down (async void).
            Log.Error("launcher: lookup failed", e);
            if (_lookup == lookup) IsLooking = false;
        }
    }

    private void SetTitle(string title)
    {
        _settingTitle = true;
        Title = title;
        _settingTitle = false;
    }

    private void SetIcon(string? asset, byte[]? icon, BitmapImage? image)
    {
        (_asset, _icon, _image) = (asset, icon, image);
        OnPropertyChanged(nameof(IconHint));
        ShowPreview();
    }

    private void ShowPreview() => Preview.Show(Title, _image);

    private static async Task<BitmapImage> DecodeAsync(byte[] png)
    {
        var image = new BitmapImage { DecodePixelType = DecodePixelType.Logical, DecodePixelWidth = 24 };
        await image.SetSourceAsync(new MemoryStream(png).AsRandomAccessStream());
        return image;
    }

    [RelayCommand]
    private async Task ChooseImageAsync()
    {
        if (await ImageImport.PickAsync(LauncherIcons.FromFileAsync) is not { } icon) return;
        var image = await DecodeAsync(icon);
        IsCustomIcon = true;
        SetIcon(null, icon, image);
    }

    [RelayCommand]
    private void UseAutomaticIcon()
    {
        IsCustomIcon = false;
        SetIcon(null, null, null);
        _lookedUp = null;
        LookUp(TimeSpan.Zero);
    }

    /// <summary>The form was closed: a lookup is only still wanted for a launcher that was saved.</summary>
    internal void Close()
    {
        if (_savedId is null) _lookup?.Cancel();
    }

    [RelayCommand]
    private void Cancel() => Closed?.Invoke();

    private bool CanSave() => LauncherList.ParseTarget(Target) is not null;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        if (LauncherList.ParseTarget(Target) is not { } target) return;
        // The found icon and title may still be those of a target that was changed a moment ago.
        if (target != _lookedUp && !IsCustomIcon) SetIcon(null, null, null);
        // Looked up again: the data may have been reloaded while the form was open.
        var launcher = _data.Data.Launchers.Find(l => l.Id == _id);
        if (launcher is null) LauncherList.Add(_data.Data, launcher = new Launcher());
        (launcher.Kind, launcher.Target) = target;
        if (!_ownTitle && target != _lookedUp) SetTitle("");
        Apply(launcher);
        _savedId = launcher.Id;
        _data.MarkChanged();
        Closed?.Invoke();
    }

    private void Apply(Launcher launcher)
    {
        launcher.Title = Title.Trim() is { Length: > 0 } title ? title : LauncherList.DefaultTitle(launcher.Kind, launcher.Target);
        launcher.IconMode = IsCustomIcon ? IconMode.Custom : IconMode.Auto;
        try
        {
            if (_icon is not null) _asset = _data.Store!.AddAsset(_icon, ".png");
            _icon = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("launcher: couldn't store the icon", e); }
        launcher.IconAsset = _asset;
    }
}
