namespace Cadence.Core;

/// <summary>
/// The app's names for Windows, and its machine-local locations. Dev builds (Debug, or Release published with
/// -p:DevIdentity=true) have their own of each, so they never touch an installed Cadence or its data. The installer
/// (installer/Cadence.iss) uses the same values. They can't change once released: Windows ties shortcuts, pins,
/// notification settings and updates to them.
/// </summary>
public static class AppPaths
{
#if DEV_IDENTITY
    public const string Name = "Cadence-Dev";
    /// <summary>What Windows shows; also the name of the "Start with Windows" entry.</summary>
    public const string DisplayName = "Cadence (Dev)";
    public const string AppUserModelId = "RegulaSmegula.Cadence.Dev";
    public const string ToastActivatorClsid = "B8F73898-089E-48EC-A572-864E4EC7771D";
    private const string OldName = "ProductivityDashboard-Dev";
#else
    public const string Name = "Cadence";
    /// <summary>What Windows shows; also the name of the "Start with Windows" entry.</summary>
    public const string DisplayName = "Cadence";
    public const string AppUserModelId = "RegulaSmegula.Cadence";
    public const string ToastActivatorClsid = "77CB84FD-83DD-45D9-9947-CAEAFD324FF3";
    private const string OldName = "ProductivityDashboard";
#endif

    public static string LocalRoot { get; } = Local(Name);

    /// <summary>Held by the Tray while it runs.</summary>
    public const string TrayMutex = $@"Local\{Name}.Tray";
    /// <summary>Held by a dashboard that works with the Tray (not --standalone).</summary>
    public const string AppMutex = $@"Local\{Name}.App";

    /// <summary>Where the app kept its files under its previous name (<see cref="Storage.OldData"/>).</summary>
    public static string OldRoot { get; } = Local(OldName);
    public static readonly string[] OldMutexes = [$@"Local\{OldName}.Tray", $@"Local\{OldName}.App"];

    public static string Logs => Path.Combine(LocalRoot, "logs");
    public static string TrayState => Path.Combine(LocalRoot, "tray-state.json");
    public static string MachineState => Path.Combine(LocalRoot, "machine.json");
    /// <summary>Offered on first run.</summary>
    public static string DefaultDataFolder => Path.Combine(LocalRoot, "Data");

    private static string Local(string name) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name);
}
