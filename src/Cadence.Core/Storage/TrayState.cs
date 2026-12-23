using System.Text.Json;
using System.Text.Json.Serialization;
using Cadence.Core.Ipc;

namespace Cadence.Core.Storage;

/// <summary>
/// tray-state.json: the Tray's heartbeat, used to end a dangling timer after a crash, and a stop
/// that isn't in the data yet (the App hasn't confirmed it, or data.json couldn't be written), so it survives a
/// shutdown or a crash. KeepTimer: the Tray exited for an update, so the timer isn't a leftover if the next one starts soon.
/// </summary>
public sealed record TrayState(DateTimeOffset LastAliveAt, TimerCommand? PendingStop = null, bool KeepTimer = false)
{
    public static void Write(TrayState state, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, JsonSerializer.SerializeToUtf8Bytes(state, StateJsonContext.Default.TrayState));
        File.Move(tmp, path, overwrite: true);
    }

    public static TrayState? Read(string path)
    {
        try { return JsonSerializer.Deserialize(File.ReadAllBytes(path), StateJsonContext.Default.TrayState); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(TrayState))]
[JsonSerializable(typeof(MachineState))]
internal sealed partial class StateJsonContext : JsonSerializerContext;
