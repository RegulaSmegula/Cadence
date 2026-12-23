using System.Text.Json;

namespace Cadence.Core.Storage;

/// <summary>machine.json: this PC's identity and its own settings. Never synced.</summary>
public sealed class MachineState
{
    public Guid MachineId { get; set; }
    /// <summary>Null until the first-run dialog has run.</summary>
    public string? DataFolder { get; set; }
    /// <summary>Open the dashboard too when Windows starts Cadence.</summary>
    public bool OpenAtStartup { get; set; } = true;
    /// <summary>Sections of the project page that are collapsed, for all projects.</summary>
    public HashSet<string> CollapsedSections { get; set; } = [];
    /// <summary>Epics whose tasks are shown on the project page.</summary>
    public HashSet<Guid> OpenEpics { get; set; } = [];
    /// <summary>The version an update is being installed of, for the dashboard that opens after it.</summary>
    public string? UpdatingTo { get; set; }

    public static string MachineName => Environment.MachineName;

    /// <summary>Reads machine.json, creating it with a new machine id if it's missing or unreadable.</summary>
    public static MachineState Load(string path)
    {
        if (Read(path) is { } existing) return existing;
        var created = new MachineState { MachineId = Guid.CreateVersion7() };
        try { Write(created, path, overwrite: false); }
        catch (IOException)
        {
            // Tray and App can start at the same moment: the first to create the file wins.
            if (Read(path) is { } winner) return winner;
            Write(created, path, overwrite: true);
        }
        return created;
    }

    public void Save(string path) => Write(this, path, overwrite: true);

    private static MachineState? Read(string path)
    {
        try
        {
            var state = JsonSerializer.Deserialize(File.ReadAllBytes(path), StateJsonContext.Default.MachineState);
            return state?.MachineId == Guid.Empty ? null : state;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private static void Write(MachineState state, string path, bool overwrite)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = $"{path}.{Environment.ProcessId}.tmp";
        File.WriteAllBytes(tmp, JsonSerializer.SerializeToUtf8Bytes(state, StateJsonContext.Default.MachineState));
        try { File.Move(tmp, path, overwrite); }
        finally { File.Delete(tmp); }
    }
}
