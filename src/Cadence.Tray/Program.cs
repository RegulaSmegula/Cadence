using Cadence.Core;
using Cadence.Core.Ipc;
using Cadence.Core.Logging;
using Cadence.Core.Storage;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Cadence.Tray;

/// <summary>
/// Without arguments (the shortcut, a pin on the taskbar) or with --open, the dashboard opens too; a Tray that is running
/// already does it then. Other arguments: --startup, from Windows at sign-in: opens it if the user wants that, once the
/// data is there. --background: the icon only. --exit closes a running Cadence; --exit-for-update does that too, but lets
/// a running timer go on in the next Tray; both return when everything has closed. Windows adds -Embedding when it starts
/// us for the answer to a reminder. Keep them working: the "Start with Windows" entry has --startup, and an update runs
/// --exit-for-update on the version that is installed.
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

        var open = args is [] || args.Contains("--open");
        using var mutex = new Mutex(true, AppPaths.TrayMutex, out var isFirst);
        if (!isFirst)
        {
            if (!open) return 0;
            // Started again (Start menu) while a Tray is running: ask it to open the dashboard. The user just launched
            // us, so we hold the foreground right; let the App window take it.
            PInvoke.AllowSetForegroundWindow(PInvoke.ASFW_ANY);
            Tell(new OpenDashboard());
            return 0;
        }

        Log.Info($"start pid {Environment.ProcessId}, {AppContext.BaseDirectory} [{string.Join(' ', args)}]");
        PInvoke.SetCurrentProcessExplicitAppUserModelID(AppPaths.AppUserModelId); // as the dashboard, for the message box below
        while (OldData.TakeOver() is { } problem)
            if (PInvoke.MessageBox(HWND.Null, problem, AppPaths.DisplayName,
                    MESSAGEBOX_STYLE.MB_RETRYCANCEL | MESSAGEBOX_STYLE.MB_ICONWARNING | MESSAGEBOX_STYLE.MB_SETFOREGROUND) != MESSAGEBOX_RESULT.IDRETRY) return 1;
        TrayHost.Run(open, atStartup: args.Contains("--startup"));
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
