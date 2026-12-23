using Cadence.Core;
using Cadence.Core.Ipc;
using Cadence.Core.Logging;
using Windows.Win32;

namespace Cadence.Tray;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        Log.Init("tray");
        using var mutex = new Mutex(true, $@"Local\{AppPaths.Name}.Tray", out var isFirst);
        if (!isFirst)
        {
            ForwardToRunningTray();
            return 0;
        }

        Log.Info($"start pid {Environment.ProcessId}, package {AppLauncher.FamilyName ?? "(none)"}");
        TrayHost.Run();
        Log.Info("exit");
        return 0;
    }

    /// <summary>Started again (Start menu, startup task) while a Tray is running: ask it to open the dashboard.</summary>
    private static void ForwardToRunningTray()
    {
        // The user just launched us, so we hold the foreground right; let the App window take it.
        PInvoke.AllowSetForegroundWindow(PInvoke.ASFW_ANY);
        using var channel = IpcChannel.ConnectAsync(2000).GetAwaiter().GetResult();
        channel?.SendAsync(new OpenDashboard()).GetAwaiter().GetResult();
        Log.Info(channel is null ? "second instance: tray pipe not reachable" : "second instance: forwarded OpenDashboard");
    }
}
