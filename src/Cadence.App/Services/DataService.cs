using Cadence.Core;
using Cadence.Core.Logging;
using Cadence.Core.Model;
using Cadence.Core.Storage;
using Cadence.ViewModels;

namespace Cadence.Services;

/// <summary>
/// The dashboard's data: the DataStore for the chosen folder, the payload in memory, saving (debounced 1.5 s
/// after the last change) and external changes. Used on the UI thread only; it must be
/// created there, so the debouncers post back to it.
/// </summary>
public sealed partial class DataService(MachineState machine) : IDisposable
{
    private Debouncer? _save;
    private Debouncer? _externalCheck;
    private FileSystemWatcher? _watcher;
    private bool _loaded;
    private bool _dirty;
    private bool _saveProblemShown;
    private HashSet<string> _knownConflictCopies = [];
    private readonly UndoHistory _history = new();

    public MachineState Machine { get; } = machine;
    public DataStore? Store { get; private set; }
    public DataPayload Data { get; private set; } = new();
    /// <summary>An external change met unsaved changes; saving waits for <see cref="LoadTheirs"/> or <see cref="KeepMine"/>.</summary>
    public bool ConflictPending { get; private set; }

    /// <summary>The payload was edited here (<see cref="MarkChanged"/>), loaded or replaced: everything shown must follow it.</summary>
    public event Action? Changed;
    /// <summary>A step was added to the undo history, or taken back or done again.</summary>
    public event Action? HistoryMoved;
    /// <summary>Reloaded after another PC changed data.json (no unsaved changes here).</summary>
    public event Action<DataHeader>? ReloadedExternal;
    /// <summary>data.json changed on disk while there are unsaved changes here.</summary>
    public event Action<DataHeader>? ConflictDetected;
    /// <summary>Conflict copies (data*.json) appeared in the data folder.</summary>
    public event Action<IReadOnlyList<string>>? ConflictCopiesFound;
    /// <summary>A save failed (message), or saving works again (null).</summary>
    public event Action<string?>? SaveProblem;

    /// <summary>Opens the data folder and loads data.json (empty if there is none). Throws <see cref="DataFileException"/>
    /// or an I/O exception; what was open before then stays open.</summary>
    public void Open(string folder)
    {
        _save ??= new Debouncer(TimeSpan.FromSeconds(1.5), SaveNow);
        _externalCheck ??= new Debouncer(TimeSpan.FromSeconds(1), CheckExternal);
        var store = new DataStore(folder, AppPaths.LocalRoot, Machine.MachineId, MachineState.MachineName);
        Store ??= store; // at startup, recovery works with it even if the file can't be read
        var data = store.Load(); // throws: at startup _loaded stays false, so nothing is saved over the unreadable file
        Close();
        Store = store;
        Data = data;
        Log.Info($"data: opened {folder}, {Describe(Store.Loaded)}");
        Loaded();
    }

    /// <summary>Recovery after an unreadable data.json: writes the given snapshot or last-written copy on top.</summary>
    public void RecoverFrom(string path)
    {
        var file = DataStore.ReadFile(path);
        Store!.SaveOnTop(file.Payload, "unreadable-before-recovery", file.Header);
        Data = file.Payload;
        Log.Info($"data: recovered from {Path.GetFileName(path)}, now {Describe(Store.Loaded)}");
        Loaded();
    }

    /// <summary>Divergence: keep the data on disk; this PC's last save goes to a snapshot.</summary>
    public void UseCurrentData()
    {
        Store!.DiscardMine();
        Log.Info("data: divergence resolved with the current data");
    }

    /// <summary>Divergence: write this PC's last save on top of the current data (which goes to a snapshot).</summary>
    public void RestoreMine()
    {
        Data = Store!.RestoreMine();
        Log.Info($"data: divergence resolved by restoring this PC's last save, now {Describe(Store.Loaded)}");
        Replaced();
    }

    // ---------------------------------------------------------------- Settings → Data

    /// <summary>Copies the current data.json to the snapshots. False if there is nothing on disk yet.</summary>
    public bool CreateSnapshot()
    {
        Flush();
        return Store!.TakeSnapshot("manual") is not null;
    }

    /// <summary>Writes a snapshot or conflict copy as a new revision on top; the current data goes to a snapshot first.</summary>
    public void Restore(string path, string snapshotReason)
    {
        var file = DataStore.ReadFile(path);
        _save?.Flush();
        KeepUnsaved("unsaved-before-restore");
        Store!.SaveOnTop(file.Payload, snapshotReason, file.Header);
        Data = file.Payload;
        Log.Info($"data: restored {Path.GetFileName(path)}, now {Describe(Store.Loaded)}");
        _dirty = false;
        ConflictPending = false;
        Replaced();
    }

    public void DismissConflictCopy(string path)
    {
        Store!.DismissConflictCopy(path);
        Log.Info($"data: moved conflict copy {Path.GetFileName(path)} to the snapshots");
        _knownConflictCopies.Remove(path);
    }

    /// <summary>
    /// Switches to another data folder. With <paramref name="copyCurrent"/> the current data.json and assets are
    /// copied there first (the old folder is left as it is); otherwise the folder's own data is loaded.
    /// </summary>
    public void SwitchFolder(string folder, bool copyCurrent)
    {
        _save?.Flush();
        if (_dirty) throw new IOException("Your last changes aren't saved yet. Try again when the current data folder can be written to.");
        var old = Store!;
        if (copyCurrent)
        {
            Directory.CreateDirectory(folder);
            if (File.Exists(old.DataPath)) File.Copy(old.DataPath, Path.Combine(folder, "data.json"));
            if (Directory.Exists(old.AssetsFolder))
            {
                var assets = Directory.CreateDirectory(Path.Combine(folder, "assets")).FullName;
                foreach (var asset in Directory.EnumerateFiles(old.AssetsFolder))
                    File.Copy(asset, Path.Combine(assets, Path.GetFileName(asset)), overwrite: true);
            }
        }
        Open(folder); // first: if it fails, everything stays with the old folder
        // last-written.json describes the old folder; kept, it would look like a divergence in the new one.
        old.ForgetLastWritten();
        Machine.DataFolder = folder;
        Machine.Save(AppPaths.MachineState);
        Log.Info($"data: switched to {folder} ({(copyCurrent ? "copied the current data" : "using its own data")})");
    }

    private void Loaded()
    {
        _loaded = true;
        _dirty = false;
        ConflictPending = false;
        Replaced();
        Watch();
    }

    /// <summary>Other data than before is in <see cref="Data"/>: the undo history was about the old one.</summary>
    private void Replaced()
    {
        _history.Reset(Data);
        HistoryMoved?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>
    /// Call after every mutation of <see cref="Data"/>; it becomes a step for undo. Not with <paramref name="undo"/> false:
    /// for changes that aren't the user's edit (the timer). Changes in a row with the same <paramref name="mergeKey"/>
    /// (typing in one field) are one step.
    /// </summary>
    public void MarkChanged(bool undo = true, string? mergeKey = null)
    {
        if (!_loaded) return;
        if (_history.Record(Data, DateTimeOffset.UtcNow, undo, mergeKey)) HistoryMoved?.Invoke();
        Touched();
    }

    private void Touched()
    {
        _dirty = true;
        if (!ConflictPending) _save!.Trigger();
        Changed?.Invoke();
    }

    /// <summary>Undoes the last edit. Returns the title of the task whose tracked time is in the way, if any.</summary>
    public string? Undo()
    {
        if (!_loaded) return null;
        if (!_history.Undo(Data, DateTimeOffset.UtcNow, out var blockedBy)) return blockedBy;
        HistoryMoved?.Invoke();
        Touched();
        return null;
    }

    public void Redo()
    {
        if (!_loaded || !_history.Redo(Data, DateTimeOffset.UtcNow)) return;
        HistoryMoved?.Invoke();
        Touched();
    }

    /// <summary>
    /// Saves pending changes now (window close, shutdown). What can't be saved goes to a snapshot: the save failed, or
    /// the Load theirs / Keep mine choice is still open.
    /// </summary>
    public void Flush()
    {
        _save?.Flush();
        try { KeepUnsaved("unsaved-at-close"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("data: unsaved changes could not be kept", e); }
    }

    private void KeepUnsaved(string reason)
    {
        if (!_loaded || !_dirty) return;
        Store!.SnapshotPayload(Data, reason);
        Log.Info($"data: unsaved changes kept in a snapshot ({reason})");
    }

    private void SaveNow()
    {
        if (!_loaded || !_dirty || ConflictPending) return;
        SaveResult result;
        try { result = Store!.Save(Data); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("data: save failed", e);
            ReportSaveProblem($"Couldn't write data.json: {e.Message} Retrying.");
            _save!.Trigger();
            return;
        }
        Log.Info($"data: save {result}, {Describe(Store.Loaded)}");
        switch (result)
        {
            case SaveResult.Saved:
                _dirty = false;
                if (_saveProblemShown) SaveProblem?.Invoke(null);
                _saveProblemShown = false;
                Ui.FreeMemory(); // an edit leaves about 0.7 MB of garbage with a lot of data
                break;
            case SaveResult.Unreadable:
                ReportSaveProblem("data.json can't be read right now (is it still syncing?). Retrying.");
                _save!.Trigger();
                break;
            case SaveResult.ExternalChange:
                CheckExternal();
                if (!ConflictPending) _save!.Trigger(); // the new file wasn't readable yet
                break;
        }
    }

    private void ReportSaveProblem(string message)
    {
        if (_saveProblemShown) return;
        _saveProblemShown = true;
        SaveProblem?.Invoke(message);
    }

    // ---------------------------------------------------------------- external changes

    private void Watch()
    {
        _watcher?.Dispose();
        Directory.CreateDirectory(Store!.DataFolder);
        _watcher = new FileSystemWatcher(Store.DataFolder, "*.json")
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        // Events arrive on the thread pool; the debouncer runs the check on the UI thread.
        _watcher.Changed += (_, _) => _externalCheck!.Trigger();
        _watcher.Created += (_, _) => _externalCheck!.Trigger();
        _watcher.Renamed += (_, _) => _externalCheck!.Trigger();
        _watcher.Deleted += (_, _) => _externalCheck!.Trigger();
        _watcher.Error += (_, e) => Log.Error("data: folder watcher error", e.GetException());
        _watcher.EnableRaisingEvents = true;
        _knownConflictCopies = [];
        CheckConflictCopies();
    }

    /// <summary>Checks the data folder now (also called when the window is activated).</summary>
    public void CheckExternal()
    {
        if (!_loaded || Store is null) return;
        try { CheckExternal(Store); }
        catch (Exception e) when (e is DataFileException or IOException or UnauthorizedAccessException)
        {
            Log.Error("data: the folder can't be read right now; trying again later", e);
            _externalCheck!.Trigger();
        }
    }

    private void CheckExternal(DataStore store)
    {
        CheckConflictCopies();
        if (ConflictPending || store.ChangedOnDisk() is not { } disk) return;

        if (!_dirty)
        {
            Data = store.Load();
            Log.Info($"data: reloaded after an external change, {Describe(disk)}");
            Replaced();
            ReloadedExternal?.Invoke(disk);
            return;
        }

        _save!.Cancel();
        ConflictPending = true;
        Log.Info($"data: external change ({Describe(disk)}) while there are unsaved changes; asking");
        ConflictDetected?.Invoke(disk);
    }

    /// <summary>Conflict: our unsaved changes go to a snapshot and the data on disk is loaded.</summary>
    public void LoadTheirs()
    {
        Store!.SnapshotPayload(Data, "before-load-theirs");
        Data = Store.Load();
        Log.Info($"data: conflict resolved with theirs, {Describe(Store.Loaded)}");
        Loaded();
    }

    /// <summary>Conflict: theirs goes to a snapshot and ours is written on top as a new revision.</summary>
    public void KeepMine()
    {
        Store!.SaveOnTop(Data, "before-keep-mine");
        Log.Info($"data: conflict resolved with mine, {Describe(Store.Loaded)}");
        _dirty = false;
        ConflictPending = false;
    }

    private void CheckConflictCopies()
    {
        var copies = Store!.FindConflictCopies();
        var isNew = copies.Any(c => !_knownConflictCopies.Contains(c));
        _knownConflictCopies = [.. copies];
        if (isNew)
        {
            Log.Info($"data: conflict copies: {string.Join(", ", copies.Select(Path.GetFileName))}");
            ConflictCopiesFound?.Invoke(copies);
        }
    }

    private void Close()
    {
        _save?.Cancel();
        _externalCheck?.Cancel();
        _watcher?.Dispose();
        _watcher = null;
        _loaded = false;
        _dirty = false;
        ConflictPending = false;
        Store = null;
        Data = new DataPayload();
    }

    public static string Describe(DataHeader? h) =>
        h is null ? "no data file" : $"rev {h.Revision} by {h.WrittenByName} at {h.WrittenAt.ToLocalTime():g}";

    public void Dispose()
    {
        Close();
        _save?.Dispose();
        _externalCheck?.Dispose();
    }
}
