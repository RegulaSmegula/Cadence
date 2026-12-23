using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml;
using Cadence.Core.Logging;
using Cadence.Core.Storage;
using Cadence.Services;

namespace Cadence.ViewModels;

/// <summary>A snapshot or conflict copy in Settings → Data.</summary>
public sealed partial class DataFileItem
{
    public required string Path { get; init; }
    public required string Title { get; init; }
    public required string Detail { get; init; }
    /// <summary>Null when the file can't be restored (a damaged data file kept for reference).</summary>
    public IRelayCommand? RestoreCommand { get; init; }
    public IRelayCommand? DismissCommand { get; init; }
    public Visibility RestoreVisibility => RestoreCommand is null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility DismissVisibility => DismissCommand is null ? Visibility.Collapsed : Visibility.Visible;
}

/// <summary>Settings → Data: folder, snapshots, conflict copies.</summary>
public sealed partial class DataSettingsViewModel : ObservableObject
{
    private readonly DataService _data;
    private readonly MainViewModel _main;

    internal DataSettingsViewModel(DataService data, MainViewModel main)
    {
        _data = data;
        _main = main;
    }

    /// <summary>Set by the view: asks a yes/no question (title, text, yes-button) and returns the answer.</summary>
    public Func<string, string, string, Task<bool>> Confirm { get; set; } = (_, _, _) => Task.FromResult(false);
    /// <summary>Set by the view: shows the folder picker.</summary>
    public Func<Task<string?>> PickFolder { get; set; } = () => Task.FromResult<string?>(null);

    [ObservableProperty]
    public partial string DataFolder { get; set; } = "";

    [ObservableProperty]
    public partial Visibility ConflictCopiesVisibility { get; set; } = Visibility.Collapsed;

    [ObservableProperty]
    public partial Visibility NoSnapshotsVisibility { get; set; } = Visibility.Collapsed;

    /// <summary><c>12 snapshots</c>; empty without any.</summary>
    [ObservableProperty]
    public partial string SnapshotCount { get; set; } = "";

    public ObservableCollection<DataFileItem> ConflictCopies { get; } = [];
    public ObservableCollection<DataFileItem> Snapshots { get; } = [];

    public void Refresh()
    {
        if (_data.Store is not { } store) return;
        DataFolder = store.DataFolder;

        ConflictCopies.Clear();
        foreach (var path in store.FindConflictCopies())
            ConflictCopies.Add(new DataFileItem
            {
                Path = path,
                Title = System.IO.Path.GetFileName(path),
                Detail = Describe(path, File.GetLastWriteTime(path)),
                RestoreCommand = new AsyncRelayCommand(() => RestoreAsync(path, "conflict copy", isConflictCopy: true)),
                DismissCommand = new RelayCommand(() => Run(() => _data.DismissConflictCopy(path))),
            });
        ConflictCopiesVisibility = ConflictCopies.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        Snapshots.Clear();
        foreach (var snapshot in store.ListSnapshots())
            Snapshots.Add(new DataFileItem
            {
                Path = snapshot.Path,
                Title = $"{snapshot.TakenAt.ToLocalTime():ddd d MMM yyyy, HH:mm} · {ReasonText(snapshot.Reason)}",
                Detail = Describe(snapshot.Path, null),
                RestoreCommand = snapshot.Reason == "unreadable-before-recovery" ? null
                    : new AsyncRelayCommand(() => RestoreAsync(snapshot.Path, $"snapshot of {snapshot.TakenAt.ToLocalTime():g}", isConflictCopy: false)),
            });
        SnapshotCount = Snapshots.Count switch { 0 => "", 1 => "1 snapshot", var n => $"{n} snapshots" };
        NoSnapshotsVisibility = Snapshots.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string Describe(string path, DateTime? modified)
    {
        string what;
        try
        {
            what = DataStore.ReadHeader(path) switch
            {
                null => "Not found",
                { WrittenByName: "" } h => $"Revision {h.Revision}",
                var h => $"Revision {h.Revision}, saved on {h.WrittenByName} at {h.WrittenAt.ToLocalTime():g}",
            };
        }
        catch (Exception e) when (e is DataFileException or IOException or UnauthorizedAccessException) { what = "Can't be read"; }
        return modified is { } m ? $"{what} · file changed {m:g}" : what;
    }

    private static string ReasonText(string reason) => reason switch
    {
        "auto" => "Automatic",
        "manual" => "Created by you",
        "before-keep-mine" => "Their version, before Keep mine",
        "before-load-theirs" => "Your unsaved changes, before Load theirs",
        "before-restore" => "Before a restore",
        "before-restore-mine" => "Before Restore mine",
        "mine-not-used" => "Your save that wasn't used",
        "conflict-copy" => "Conflict copy",
        "unreadable-before-recovery" => "Damaged data file",
        "unsaved-at-close" => "Unsaved changes at close",
        "unsaved-before-restore" => "Unsaved changes, before a restore",
        _ => reason,
    };

    [RelayCommand]
    private async Task OpenFolderAsync() =>
        await Windows.System.Launcher.LaunchFolderPathAsync(DataFolder);

    [RelayCommand]
    private void CreateSnapshot() => Run(() =>
    {
        if (!_data.CreateSnapshot())
            _main.Show(new Notice { Key = "settings", Title = "Nothing to snapshot yet", Message = "There's no saved data in the data folder yet." });
    });

    private async Task RestoreAsync(string path, string what, bool isConflictCopy)
    {
        if (!await Confirm($"Restore the {what}?",
                "It replaces the current data everywhere it syncs to. The current data goes to a snapshot first, so you can go back.",
                "Restore"))
            return;
        Run(() =>
        {
            _data.Restore(path, "before-restore");
            if (isConflictCopy) _data.DismissConflictCopy(path);
            _main.Show(new Notice { Key = "settings", Title = $"Restored the {what}" }, TimeSpan.FromSeconds(8));
        });
    }

    [RelayCommand]
    private async Task ChangeFolderAsync()
    {
        if (_data.ConflictPending)
        {
            _main.Show(new Notice { Key = "settings", Title = "Choose Load theirs or Keep mine first", Severity = Microsoft.UI.Xaml.Controls.InfoBarSeverity.Warning });
            return;
        }
        if (await PickFolder() is not { } folder) return;
        if (string.Equals(System.IO.Path.GetFullPath(folder).TrimEnd('\\'), System.IO.Path.GetFullPath(DataFolder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;

        var target = System.IO.Path.Combine(folder, "data.json");
        bool copy;
        if (File.Exists(target))
        {
            DataHeader header;
            try { header = DataStore.ReadFile(target).Header; }
            catch (Exception e) when (e is DataFileException or IOException or UnauthorizedAccessException)
            {
                _main.Show(new Notice { Key = "settings", Title = "That folder's data can't be read", Message = e.Message, Severity = Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error });
                return;
            }
            if (!await Confirm("Use the data in that folder?",
                    $"{folder} already has data (revision {header.Revision}, saved on {header.WrittenByName} at {header.WrittenAt.ToLocalTime():g}). The dashboard switches to it; your current data stays in {DataFolder}.",
                    "Use that data"))
                return;
            copy = false;
        }
        else
        {
            if (!await Confirm("Move your data there?",
                    $"Your data is copied to {folder} and used from there. The old folder, {DataFolder}, is left as it is.",
                    "Move data"))
                return;
            copy = true;
        }
        Run(() => _data.SwitchFolder(folder, copy));
    }

    /// <summary>Runs a data operation, shows what went wrong if it fails, and refreshes the lists.</summary>
    private void Run(Action action)
    {
        try { action(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DataFileException)
        {
            Log.Error("settings: data operation failed", e);
            _main.Show(new Notice { Key = "settings", Title = "That didn't work", Message = e.Message, Severity = Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error });
        }
        Refresh();
    }
}
