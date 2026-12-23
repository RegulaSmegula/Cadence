using Cadence.Core;
using Cadence.Core.Ipc;
using Cadence.Core.Logging;
using Cadence.Core.Storage;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Cadence.Tray;

/// <summary>
/// Arguments, for the installer (keep them working: an update runs them on the version that is installed):
/// --open also opens the dashboard; --exit closes a running Cadence; --exit-for-update does that too, but lets a running
/// timer go on in the next Tray. The last two return when everything has closed.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Log.Init("tray");
        if (args is ["--exit" or "--exit-for-update"])
        {
            if (Mutex.TryOpenExisting(AppPaths.TrayMutex, out var running))
            {
                running.Dispose();
                Tell(new ExitTray(KeepTimer: args[0] == "--exit-for-update"));
            }
            AppLauncher.WaitForExit(TimeSpan.FromSeconds(20));
            return 0;
        }

        using var mutex = new Mutex(true, AppPaths.TrayMutex, out var isFirst);
        if (!isFirst)
        {
            // Started again (Start menu) while a Tray is running: ask it to open the dashboard. The user just launched
            // us, so we hold the foreground right; let the App window take it.
            PInvoke.AllowSetForegroundWindow(PInvoke.ASFW_ANY);
            Tell(new OpenDashboard());
            return 0;
        }

        Log.Info($"start pid {Environment.ProcessId}, {AppContext.BaseDirectory} [{string.Join(' ', args)}]");
        while (OldData.TakeOver() is { } problem)
            if (PInvoke.MessageBox(HWND.Null, problem, AppPaths.DisplayName,
                    MESSAGEBOX_STYLE.MB_RETRYCANCEL | MESSAGEBOX_STYLE.MB_ICONWARNING | MESSAGEBOX_STYLE.MB_SETFOREGROUND) != MESSAGEBOX_RESULT.IDRETRY) return 1;
        TrayHost.Run(open: args.Contains("--open"));
        Log.Info("exit");
        return 0;
    }

    private static void Tell(IpcMessage message)
    {
        using var channel = IpcChannel.ConnectAsync(2000).GetAwaiter().GetResult();
        channel?.SendAsync(message).GetAwaiter().GetResult();
        Log.Info(channel is null ? "second instance: tray pipe not reachable" : $"second instance: sent {message}");
    }
}
