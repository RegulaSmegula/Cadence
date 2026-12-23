using System.Text.Json;
using Cadence.Core.Logging;

namespace Cadence.Core.Storage;

/// <summary>
/// The app was called ProductivityDashboard before. On the first start under the new name this copies what it kept on
/// this PC; the old folder is only ever read. Both processes call it before anything else touches the new folder.
/// </summary>
/// <remarks>
/// machine.json is written last and in one go, so it says that the copy is complete. Until then <see cref="Marker"/>
/// tells a copy that was cut short, which is done again, from a folder with data of its own, which is left alone.
/// </remarks>
public static class OldData
{
    public const string Marker = "copying-old-data";

    /// <summary>Null when done, or when there was nothing to do; otherwise what to tell the user, who can try again.</summary>
    public static string? TakeOver() => TakeOver(AppPaths.OldRoot, AppPaths.LocalRoot, AppPaths.OldMutexes);

    public static string? TakeOver(string oldRoot, string newRoot, string[] oldMutexes)
    {
        if (!IsNeeded(oldRoot, newRoot)) return null; // every start but the first
        try
        {
            using var one = new Mutex(false, $@"Local\{AppPaths.Name}.OldData"); // Tray and App can start at the same moment
            try { one.WaitOne(); }
            catch (AbandonedMutexException) { }
            try
            {
                if (!IsNeeded(oldRoot, newRoot)) return null;
                // It may have changes it hasn't saved, and two running versions would remind and save twice.
                if (Array.Exists(oldMutexes, IsHeld))
                    return "Productivity Dashboard, the previous version of Cadence, is still running.\n\nRight-click its icon next to the clock, choose Quit, and then try again.";
                Copy(oldRoot, newRoot);
            }
            finally { one.ReleaseMutex(); }
            Log.Info($"old data: copied from {oldRoot}");
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error("old data: copying failed", e);
            return $"Your data from Productivity Dashboard couldn't be copied to Cadence. The original is untouched.\n\n{e.Message}";
        }
    }

    private static bool IsNeeded(string oldRoot, string newRoot)
    {
        if (File.Exists(Path.Combine(newRoot, "machine.json")) || !File.Exists(Path.Combine(oldRoot, "machine.json"))) return false;
        return File.Exists(Path.Combine(newRoot, Marker)) || !Directory.Exists(newRoot)
            || Directory.EnumerateFileSystemEntries(newRoot).All(e => Path.GetFileName(e) == "logs");
    }

    private static void Copy(string oldRoot, string newRoot)
    {
        Directory.CreateDirectory(newRoot);
        var marker = Path.Combine(newRoot, Marker);
        File.WriteAllText(marker, "");

        MachineState? machine = null;
        try { machine = JsonSerializer.Deserialize(File.ReadAllBytes(Path.Combine(oldRoot, "machine.json")), StateJsonContext.Default.MachineState); }
        catch (JsonException e) { Log.Error("old data: machine.json is unreadable; the data folder will be asked for", e); }
        machine ??= new MachineState();
        if (machine.MachineId == Guid.Empty) machine.MachineId = Guid.CreateVersion7();

        foreach (var name in new[] { "last-written.json", "tray-state.json" }) CopyFile(Path.Combine(oldRoot, name), newRoot);
        CopyFiles(Path.Combine(oldRoot, "snapshots"), Path.Combine(newRoot, "snapshots"), "*.json");

        if (machine.DataFolder is { } folder && Inside(folder, oldRoot) is { } relative)
        {
            machine.DataFolder = Path.Combine(newRoot, relative == "." ? "Data" : relative);
            CopyFiles(folder, machine.DataFolder, "data*.json"); // with conflict copies, if there are any
            CopyFiles(Path.Combine(folder, "assets"), Path.Combine(machine.DataFolder, "assets"), "*");
        }

        machine.Save(Path.Combine(newRoot, "machine.json"));
        File.Delete(marker);
    }

    private static void CopyFiles(string from, string to, string pattern)
    {
        if (!Directory.Exists(from)) return;
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from, pattern)) CopyFile(file, to);
    }

    private static void CopyFile(string file, string to)
    {
        if (File.Exists(file)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
    }

    /// <summary>The path from root to folder, or null if the folder is somewhere else.</summary>
    private static string? Inside(string folder, string root)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(folder));
        return Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ? null : relative;
    }

    private static bool IsHeld(string mutex)
    {
        if (!Mutex.TryOpenExisting(mutex, out var held)) return false;
        held.Dispose();
        return true;
    }
}
