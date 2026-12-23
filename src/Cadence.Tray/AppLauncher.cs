using System.Diagnostics;
using Cadence.Core.Logging;
using Windows.Win32;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Shell;

namespace Cadence.Tray;

/// <summary>Starts the dashboard process: by AUMID when packaged, by exe path otherwise.</summary>
internal static unsafe class AppLauncher
{
    private static readonly Guid ClsidApplicationActivationManager = new("45BA127D-10A8-46EA-8AB7-56EA9078943C");

    public static string? FamilyName { get; } = GetFamilyName();

    public static void Launch(string args = "")
    {
        try
        {
            if (FamilyName is null)
            {
                Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "Cadence.App.exe"), args));
            }
            else
            {
                PInvoke.CoCreateInstance(ClsidApplicationActivationManager, null, CLSCTX.CLSCTX_LOCAL_SERVER,
                    out IApplicationActivationManager* manager).ThrowOnFailure();
                try { manager->ActivateApplication($"{FamilyName}!App", args, ACTIVATEOPTIONS.AO_NONE, out _); }
                finally { manager->Release(); }
            }
            Log.Info("launched app");
        }
        catch (Exception e)
        {
            Log.Error("launch app failed", e);
        }
    }

    private static string? GetFamilyName()
    {
        const int capacity = 256;
        var buffer = stackalloc char[capacity];
        uint length = capacity;
        return PInvoke.GetCurrentPackageFamilyName(&length, buffer) == 0 ? new string(buffer, 0, (int)length - 1) : null;
    }
}
