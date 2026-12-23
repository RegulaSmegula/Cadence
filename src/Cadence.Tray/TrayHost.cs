using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Cadence.Core;
using Cadence.Core.Ipc;
using Cadence.Core.Logging;
using Cadence.Core.Model;
using Cadence.Core.Storage;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Cadence.Tray;

/// <summary>The tray icon, its hidden window and message loop, and the pipe server. All state lives on the UI thread.</summary>
internal static class TrayHost
{
    private const uint WmTray = PInvoke.WM_APP + 1;
    private const uint WmInvoke = PInvoke.WM_APP + 2;
    private const uint NinKeySelect = PInvoke.NIN_SELECT | 1; // NIN_SELECT | NINF_KEY
    private const uint IconId = 1;
    private const uint CmdOpen = 1, CmdQuit = 2, CmdStop = 3, CmdResume = 4;
    private const long LaunchGraceMs = 15_000;

    private static readonly ConcurrentQueue<Action> Pending = new();
    private static HWND _hwnd;
    private static HICON _idleIcon, _runningIcon;
    private static string _tip = "";
    private static bool _iconAdded;
    private static uint _taskbarCreated;
    private static IpcChannel? _app;
    /// <summary>The App connection holding the data writer role; null while the Tray is the writer.</summary>
    private static IpcChannel? _writer;
    private static int _appPid;
    private static long _launchedAt = -LaunchGraceMs;
    /// <summary>To send when the App being launched says hello.</summary>
    private static OpenTask? _openTask;
    /// <summary>Started by Windows, and the dashboard still has to open once the data is there.</summary>
    private static bool _openWhenReady;

    /// <summary>The App has the data; otherwise the Tray may write it.</summary>
    public static bool AppIsWriter => _writer is { IsConnected: true };

    public static unsafe void Run(bool open, bool atStartup)
    {
        EnableDarkMenus();
        var instance = (HINSTANCE)(nint)PInvoke.GetModuleHandle((PCWSTR)null).Value;
        fixed (char* className = "Cadence.Tray")
        {
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &WndProc,
                hInstance = instance,
                lpszClassName = className,
            };
            if (PInvoke.RegisterClassEx(&wc) == 0) Log.Error($"RegisterClassEx failed: {Marshal.GetLastPInvokeError()}");
            // Hidden top-level window, not message-only: message-only windows miss the
            // TaskbarCreated broadcast, power broadcasts and the end of the session.
            _hwnd = PInvoke.CreateWindowEx(0, className, className, 0, 0, 0, 0, 0, HWND.Null, HMENU.Null, instance, null);
        }
        if (_hwnd.IsNull) Log.Error($"CreateWindowEx failed: {Marshal.GetLastPInvokeError()}");
        fixed (char* name = "TaskbarCreated") _taskbarCreated = PInvoke.RegisterWindowMessage(name);

        // Sleep on a PC with Modern Standby is only announced to windows that ask for it.
        PInvoke.RegisterSuspendResumeNotification((HANDLE)(nint)_hwnd.Value, REGISTER_NOTIFICATION_FLAGS.DEVICE_NOTIFY_WINDOW_HANDLE);

        AddIcon();
        Log.Info($"startup processStart->iconReady {Log.SinceProcessStart()} ms");

        TrayTimer.Init(AppIsRunning());
        Reminder.Register();
        _ = ServePipeAsync();
        if (open) ShowDashboard();
        else if (atStartup) _ = OpenWhenReadyAsync();

        MSG msg;
        while (PInvoke.GetMessage(&msg, HWND.Null, 0, 0) > 0)
        {
            PInvoke.TranslateMessage(&msg);
            PInvoke.DispatchMessage(&msg);
        }
    }

    private static async Task OpenWhenReadyAsync()
    {
        var machine = MachineState.Load(AppPaths.MachineState);
        if (!machine.OpenAtStartup) return;
        _openWhenReady = true;
        // Not on the UI thread: a cloud drive can take long to answer, and the icon has to work meanwhile.
        var ready = await Task.Run(() => StartupWait.UntilAsync(() => StartupWait.IsReady(machine, AppPaths.LocalRoot), StartupWait.Patience, StartupWait.Interval));
        Post(() =>
        {
            if (!_openWhenReady) return; // it was opened by hand
            _openWhenReady = false;
            Log.Info(ready ? "startup: opening the dashboard" : "startup: the data didn't come in time; staying in the tray");
            if (ready) ShowDashboard();
        });
    }

    private static bool AppIsRunning()
    {
        if (!Mutex.TryOpenExisting(AppPaths.AppMutex, out var mutex)) return false;
        mutex.Dispose();
        return true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe LRESULT WndProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        try
        {
            switch (msg)
            {
                case WmTray:
                    var ev = (uint)(lParam.Value & 0xFFFF);
                    if (ev is PInvoke.NIN_SELECT or NinKeySelect) ShowDashboard();
                    else if (ev == PInvoke.WM_CONTEXTMENU) ShowMenu((short)(wParam.Value & 0xFFFF), (short)((wParam.Value >> 16) & 0xFFFF));
                    return default;
                case PInvoke.WM_COMMAND:
                    return default;
                case WmInvoke:
                    RunPending();
                    return default;
                case PInvoke.WM_POWERBROADCAST when wParam.Value == PInvoke.PBT_APMSUSPEND:
                    // Comes twice where both the broadcast and the registration deliver; the second finds no timer.
                    Log.Info("the PC goes to sleep");
                    TrayTimer.StopMine(SessionEndReason.Suspend);
                    return (LRESULT)1;
                case PInvoke.WM_ENDSESSION when wParam.Value != 0:
                    EndSession();
                    return default;
                case PInvoke.WM_DESTROY:
                    PInvoke.PostQuitMessage(0);
                    return default;
            }
            if (msg == _taskbarCreated && msg != 0)
            {
                Log.Info("explorer restarted; re-adding icon");
                AddIcon();
                return default;
            }
        }
        catch (Exception e)
        {
            Log.Error($"window message {msg:X} failed", e);
        }
        return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    /// <summary>Runs an action on the UI thread.</summary>
    public static void Post(Action action)
    {
        Pending.Enqueue(action);
        PInvoke.PostMessage(_hwnd, WmInvoke, default, default);
    }

    private static void RunPending()
    {
        while (Pending.TryDequeue(out var action)) action();
    }

    private static unsafe HICON LoadIcon(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", name);
        fixed (char* p = path)
        {
            var icon = (HICON)(nint)PInvoke.LoadImage(HINSTANCE.Null, p, GDI_IMAGE_TYPE.IMAGE_ICON,
                    PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXSMICON),
                    PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CYSMICON),
                    IMAGE_FLAGS.LR_LOADFROMFILE).Value;
            if (icon.IsNull) Log.Error($"could not load tray icon from {path}");
            return icon;
        }
    }

    private static unsafe void AddIcon()
    {
        if (_idleIcon.IsNull) _idleIcon = LoadIcon("AppIcon.ico");
        var data = NewIconData();
        data.uFlags = NOTIFY_ICON_DATA_FLAGS.NIF_MESSAGE | NOTIFY_ICON_DATA_FLAGS.NIF_ICON
            | NOTIFY_ICON_DATA_FLAGS.NIF_TIP | NOTIFY_ICON_DATA_FLAGS.NIF_SHOWTIP;
        data.uCallbackMessage = WmTray;
        SetLook(ref data);
        if (!PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_ADD, &data)) Log.Error("Shell_NotifyIcon(NIM_ADD) failed");
        data.Anonymous.uVersion = PInvoke.NOTIFYICON_VERSION_4;
        PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_SETVERSION, &data);
        _iconAdded = true;
    }

    /// <summary>The icon and tooltip for the timer: <c>● Write the plan · 1h 23m</c>.</summary>
    private static void SetLook(ref NOTIFYICONDATAW data)
    {
        var running = TrayTimer.State.TaskId is not null;
        if (running && _runningIcon.IsNull) _runningIcon = LoadIcon("TrayRunning.ico");
        data.hIcon = running ? _runningIcon : _idleIcon;
        _tip = running ? $"● {Shorten(TrayTimer.State.Title, 100)} · {TrayTimer.Elapsed}" : "Cadence"; // at most 127 characters
        data.szTip = _tip;
    }

    /// <summary>Call when the timer or its elapsed minutes changed.</summary>
    public static unsafe void ShowTimer()
    {
        if (!_iconAdded) return;
        var before = _tip;
        var data = NewIconData();
        data.uFlags = NOTIFY_ICON_DATA_FLAGS.NIF_ICON | NOTIFY_ICON_DATA_FLAGS.NIF_TIP | NOTIFY_ICON_DATA_FLAGS.NIF_SHOWTIP;
        SetLook(ref data);
        if (_tip != before) PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_MODIFY, &data);
    }

    private static string Shorten(string text, int length) => text.Length <= length ? text : text[..(length - 1)] + "…";

    private static unsafe void RemoveIcon()
    {
        var data = NewIconData();
        PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_DELETE, &data);
    }

    private static unsafe NOTIFYICONDATAW NewIconData() => new()
    {
        cbSize = (uint)sizeof(NOTIFYICONDATAW),
        hWnd = _hwnd,
        uID = IconId,
    };

    private static unsafe void ShowMenu(int x, int y)
    {
        TrayTimer.ReloadIfChanged();
        var timer = TrayTimer.State; // may change while the menu is open
        var (timerCommand, timerText) = timer.TaskId is not null ? (CmdStop, $"Stop: {Shorten(timer.Title, 50)} ({TrayTimer.Elapsed})")
            : timer.LastTaskId is not null ? (CmdResume, $"Resume: {Shorten(timer.LastTitle, 50)}") : (0u, "");
        var menu = PInvoke.CreatePopupMenu();
        fixed (char* open = "Open dashboard")
        fixed (char* quit = "Quit")
        fixed (char* timerItem = timerText.Replace("&", "&&"))
        {
            PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, CmdOpen, open);
            if (timerCommand != 0) PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, timerCommand, timerItem);
            PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, null);
            PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, CmdQuit, quit);
        }
        PInvoke.SetMenuDefaultItem(menu, CmdOpen, 0);
        PInvoke.SetForegroundWindow(_hwnd); // so the menu closes when the user clicks elsewhere
        var command = (uint)PInvoke.TrackPopupMenuEx(menu,
            (uint)(TRACK_POPUP_MENU_FLAGS.TPM_RETURNCMD | TRACK_POPUP_MENU_FLAGS.TPM_RIGHTBUTTON | TRACK_POPUP_MENU_FLAGS.TPM_BOTTOMALIGN),
            x, y, _hwnd, null).Value;
        PInvoke.DestroyMenu(menu);

        if (command == CmdOpen) ShowDashboard();
        else if (command == CmdQuit) Quit();
        else if (command == CmdStop && TrayTimer.State.StartedAt == timer.StartedAt) TrayTimer.Stop(DateTimeOffset.UtcNow, SessionEndReason.Manual);
        else if (command == CmdResume) TrayTimer.Resume(timer.LastTaskId!.Value);
    }

    /// <summary>Opens the dashboard with a task in front; with <paramref name="time"/>, ready to correct its last session.</summary>
    public static void OpenTask(Guid task, bool time)
    {
        var message = new OpenTask(task, time);
        if (_app is { IsConnected: true } app)
        {
            PInvoke.AllowSetForegroundWindow((uint)_appPid);
            _ = SendAsync(app, message);
            return;
        }
        _openTask = message;
        ShowDashboard();
    }

    /// <summary>False when the App isn't the writer: the Tray has to do it.</summary>
    public static bool SendToWriter(IpcMessage message)
    {
        if (!AppIsWriter) return false;
        _ = SendAsync(_writer!, message);
        return true;
    }

    public static void ShowDashboard()
    {
        _openWhenReady = false;
        if (_app is { IsConnected: true } app)
        {
            PInvoke.AllowSetForegroundWindow((uint)_appPid);
            _ = SendAsync(app, new OpenDashboard());
            return;
        }
        if (Environment.TickCount64 - _launchedAt < LaunchGraceMs)
        {
            Log.Info("open: app launch already pending");
            return;
        }
        _launchedAt = Environment.TickCount64;
        AppLauncher.Launch();
    }

    private static void Quit()
    {
        Log.Info("quit");
        TrayTimer.StopMine(SessionEndReason.Manual); // nobody would keep an eye on it
        if (_app is { IsConnected: true } app) SendAsync(app, new Shutdown()).Wait(1000);
        RemoveIcon();
        PInvoke.DestroyWindow(_hwnd);
    }

    /// <summary>
    /// For the installer. Waits for the dashboard to be gone, so its files can be replaced, and so that nothing it still
    /// sends can overwrite the note that the timer goes on.
    /// </summary>
    private static void Exit(bool keepTimer)
    {
        Log.Info($"exit asked for{(keepTimer ? ", for an update" : "")}");
        if (!keepTimer) TrayTimer.StopMine(SessionEndReason.Manual);
        if (_app is { IsConnected: true } app)
        {
            try
            {
                using var process = Process.GetProcessById(_appPid);
                SendAsync(app, new Shutdown()).Wait(1000);
                if (!process.WaitForExit(10_000)) Log.Error("the dashboard didn't close in time");
            }
            catch (ArgumentException) { } // it's gone already
        }
        if (keepTimer) TrayTimer.KeepForNextTray();
        RemoveIcon();
        PInvoke.DestroyWindow(_hwnd);
    }

    /// <summary>
    /// Shutdown, restart or sign-out; the process ends when this returns. The App gets up to 2 s to save and close. A
    /// stop it didn't get to is in tray-state.json and goes into the data at the next start.
    /// </summary>
    private static void EndSession()
    {
        Log.Info("the session ends");
        TrayTimer.StopMine(SessionEndReason.Shutdown);
        if (_app is not { IsConnected: true } app) return;
        _ = SendAsync(app, new Shutdown());
        for (var i = 0; i < 100 && _app is not null; i++)
        {
            Thread.Sleep(20);
            RunPending(); // the App's answers
        }
    }

    private static async Task ServePipeAsync()
    {
        while (true)
        {
            var server = IpcChannel.CreateServer();
            try
            {
                await server.WaitForConnectionAsync();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Error("pipe accept failed", e);
                server.Dispose();
                await Task.Delay(1000);
                continue;
            }
            _ = HandleClientAsync(new IpcChannel(server));
        }
    }

    private static async Task HandleClientAsync(IpcChannel channel)
    {
        using (channel)
        {
            await foreach (var message in channel.ReadAllAsync())
            {
                switch (message)
                {
                    case Hello { Process: "app" } hello:
                        Log.Info($"hello from app pid {hello.Pid}");
                        await SendAsync(channel, new Hello("tray", Environment.ProcessId));
                        Post(() =>
                        {
                            _app = channel;
                            _appPid = hello.Pid;
                            _launchedAt = -LaunchGraceMs;
                            _openWhenReady = false;
                            if (_openTask is { } open) _ = SendAsync(channel, open);
                            _openTask = null;
                        });
                        break;
                    case OpenDashboard:
                        Post(ShowDashboard);
                        break;
                    case AcquireWriter:
                        Post(() => GrantWriter(channel));
                        break;
                    case TimerState state:
                        Post(() => { if (_writer == channel) TrayTimer.OnAppState(state); });
                        break;
                    case ExitTray exit:
                        Post(() => Exit(exit.KeepTimer));
                        break;
                    case ReleaseWriter release:
                        Post(() =>
                        {
                            if (_writer != channel) return;
                            _writer = null;
                            Log.Info($"writer: released by app at rev {release.Revision?.ToString() ?? "-"}; tray is the writer");
                            TrayTimer.Reload();
                        });
                        break;
                }
            }
        }
        Post(() =>
        {
            if (_writer == channel)
            {
                // The App crashed or was killed without releasing: take the writer role back.
                _writer = null;
                Log.Info("writer: app disconnected without releasing; reclaimed by tray");
                TrayTimer.Reload();
            }
            if (_app != channel) return;
            _app = null;
            Log.Info("app disconnected");
        });
    }

    private static void GrantWriter(IpcChannel channel)
    {
        // Nothing to flush: the Tray's own writes are done at once. A stop that failed goes to the App with its first TimerState.
        _writer = channel;
        var revision = DataRevision();
        Log.Info($"writer: granted to app at rev {revision?.ToString() ?? "-"}");
        _ = SendAsync(channel, new WriterGranted(revision));
    }

    public static long? DataRevision()
    {
        try
        {
            return MachineState.Load(AppPaths.MachineState).DataFolder is { } folder
                ? DataStore.ReadHeader(Path.Combine(folder, "data.json"))?.Revision
                : null;
        }
        catch (Exception e) when (e is DataFileException or IOException or UnauthorizedAccessException)
        {
            Log.Error("could not read the data header", e);
            return null;
        }
    }

    private static async Task SendAsync(IpcChannel channel, IpcMessage message)
    {
        try { await channel.SendAsync(message); }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { Log.Error($"send {message} failed", e); }
    }

    /// <summary>
    /// Lets the Win32 tray menu follow the system dark/light theme. Undocumented uxtheme ordinal 135
    /// (SetPreferredAppMode, AllowDark = 1); used by Notepad++, Windows Terminal and others. No-op if missing.
    /// </summary>
    private static unsafe void EnableDarkMenus()
    {
        fixed (char* dll = "uxtheme.dll")
        {
            var uxtheme = PInvoke.LoadLibrary(dll);
            if (uxtheme.IsNull) return;
            var setPreferredAppMode = (delegate* unmanaged[Stdcall]<int, int>)PInvoke.GetProcAddress(uxtheme, (PCSTR)(byte*)135).Value;
            if (setPreferredAppMode != null) setPreferredAppMode(1);
        }
    }
}
