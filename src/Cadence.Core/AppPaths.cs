namespace Cadence.Core;

/// <summary>
/// Machine-local locations. Dev builds (Debug, or Release published with -p:DevIdentity=true) use a separate
/// "-Dev" root, so they never touch real data.
/// </summary>
public static class AppPaths
{
#if DEV_IDENTITY
    public const string Name = "Cadence-Dev";
#else
    public const string Name = "Cadence";
#endif

    public static string LocalRoot { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Name);

    /// <summary>Held by a dashboard that works with the Tray (not --standalone).</summary>
    public const string AppMutex = $@"Local\{Name}.App";

    public static string Logs => Path.Combine(LocalRoot, "logs");
    public static string TrayState => Path.Combine(LocalRoot, "tray-state.json");
    public static string MachineState => Path.Combine(LocalRoot, "machine.json");
    /// <summary>Offered on first run.</summary>
    public static string DefaultDataFolder => Path.Combine(LocalRoot, "Data");
}
