using Microsoft.UI.Xaml;
using Cadence.Core;
using Cadence.Core.Ipc;
using Cadence.Core.Logging;
using Cadence.Core.Model;
using Cadence.Core.Storage;
using Cadence.Services;
using Cadence.ViewModels;
using Cadence.Views;

namespace Cadence;

public partial class App : Application
{
    public static MainWindow Window { get; private set; } = null!;
    public static DataService Data { get; private set; } = null!;
    private static IpcChannel? _tray;
    /// <summary>Tells a (re)starting Tray that a dashboard is alive, so a running timer isn't a leftover from a crash.</summary>
    private static Mutex? _alive;
    /// <summary>What to do once the data is loaded; null when it is.</summary>
    private static List<Action>? _whenLoaded = [];
    private static TimerState? _sentTimer;
    private static readonly TaskCompletionSource _writerGranted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public App()
    {
        Log.Init("app");
        InitializeComponent();
        UnhandledException += (_, e) => Log.Error("unhandled exception", e.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var commandLine = Environment.GetCommandLineArgs();
        var standalone = commandLine.Contains("--standalone");
        Log.Info($"start pid {Environment.ProcessId} args [{string.Join(' ', commandLine.Skip(1))}]");

        // Dev/screenshot switch (like --theme): --today yyyy-MM-dd.
        if (Option(commandLine, "--today") is { } day && DateOnly.TryParseExact(day, "yyyy-MM-dd", out var today))
            DashboardViewModel.TodayOverride = today;
        Data = new DataService(MachineState.Load(AppPaths.MachineState));
        Window = new MainWindow(new MainViewModel(Data));
        Window.Closed += (_, _) => OnClosed();
        // Re-check the data folder whenever the window comes to the front.
        Window.Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) return;
            Data.CheckExternal();
            Window.ViewModel.Dashboard.CheckDate();
            Window.ViewModel.Dashboard.Launchers.CheckTargets();
        };
        // Dev/screenshot switches (tools/screenshot.ps1): --theme light|dark, --backdrop <mode>.
        if (Option(commandLine, "--theme") is { } theme && Enum.TryParse<ElementTheme>(theme, true, out var requested))
            Window.SetTheme(requested);
        if (Option(commandLine, "--backdrop") is { } backdrop && Enum.TryParse<BackgroundMode>(backdrop, true, out var mode))
            Window.ForceBackground(mode);
        Window.Activate();
        Log.Info($"startup processStart->windowShown {Log.SinceProcessStart()} ms");

        _ = StartAsync(standalone);
    }

    /// <summary>
    /// Becomes the data writer (AcquireWriter → WriterGranted; standalone: always the writer),
    /// then loads the data.
    /// </summary>
    private static async Task StartAsync(bool standalone)
    {
        if (standalone) Log.Info("standalone");
        else
        {
            _alive = new Mutex(false, AppPaths.AppMutex);
            var tray = await IpcChannel.ConnectAsync(2000);
            _ = ServeTrayAsync(tray);
            if (tray is null) Log.Info("tray not reachable; running without it for now");
            else if (await Task.WhenAny(_writerGranted.Task, Task.Delay(5000)) != _writerGranted.Task)
                Log.Error("writer: no grant from tray within 5 s; continuing as writer");
        }
        try
        {
            if (!await LoadDataAsync()) return;
        }
        catch (Exception e)
        {
            // Without this the dashboard would stay open and empty, and drop every edit.
            Log.Error("data: load failed unexpectedly", e);
            await DataDialogs.LoadFailedAsync(Window.XamlRoot, e.Message);
            Window.Close();
            return;
        }

        Data.Changed += SendTimerState;
        SendTimerState();
        var waiting = _whenLoaded!;
        _whenLoaded = null;
        foreach (var action in waiting) action();
    }

    /// <summary>
    /// Talks to the Tray for the lifetime of the process, and connects again when it restarts. Continuations run on
    /// the UI thread (WinUI installs a DispatcherQueue SynchronizationContext), so the window can be used directly.
    /// </summary>
    private static async Task ServeTrayAsync(IpcChannel? tray)
    {
        while (true)
        {
            if (tray is not null)
            {
                _tray = tray;
                await SendAsync(new Hello("app", Environment.ProcessId));
                await SendAsync(new AcquireWriter());
                _sentTimer = null;
                if (_whenLoaded is null) SendTimerState();
                await ReadFromTrayAsync(tray);
                _tray = null;
                tray.Dispose();
            }
            do await Task.Delay(3000);
            while ((tray = await IpcChannel.ConnectAsync(500)) is null);
        }
    }

    /// <summary>The Tray's answer to <see cref="AskStartup"/>.</summary>
    internal static event Action<StartupInfo>? StartupReceived;

    /// <summary>Reads "Start with Windows" (null) or sets it, through the Tray. False: the Tray isn't running.</summary>
    internal static bool AskStartup(bool? on)
    {
        if (_tray is null) return false;
        _ = SendAsync(new SetStartup(on));
        return true;
    }

    private static async Task SendAsync(IpcMessage message)
    {
        if (_tray is not { } tray) return;
        try { await tray.SendAsync(message); }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { Log.Error($"send {message.GetType().Name} failed", e); }
    }

    /// <summary>Keeps the Tray's icon, menu and reminders right: after loading and after every change that matters to it.</summary>
    private static void SendTimerState()
    {
        if (_tray is null) return;
        var state = TimerState.From(Data.Data);
        if (state == _sentTimer) return;
        _sentTimer = state;
        _ = SendAsync(state);
    }

    private static void WhenLoaded(Action action)
    {
        if (_whenLoaded is { } waiting) waiting.Add(action);
        else action();
    }

    /// <summary>Something happened in the Tray (menu, reminder, sleep, shutdown). Saved at once: the PC may be going down.</summary>
    private static void Apply(TimerCommand command)
    {
        var applied = TaskTimer.Apply(Data.Data, command, Data.Machine.MachineId, MachineState.MachineName);
        Log.Info($"timer: {command.Kind} from tray, reason {command.Reason}{(applied ? "" : " (ignored: not running any more)")}");
        if (!applied) return;
        Data.MarkChanged(undo: false);
        if (!Data.ConflictPending) Data.Flush();
    }

    /// <summary>Last save, then hand the writer role back to the Tray. The process exits after this.</summary>
    private static void OnClosed()
    {
        Log.Info("window closed");
        Data.Flush();
        if (_tray is { IsConnected: true } tray)
        {
            // The UI thread is about to go away: send without its synchronization context and wait briefly.
            var revision = Data.Store?.Loaded?.Revision;
            if (Task.Run(() => tray.SendAsync(new ReleaseWriter(revision))).Wait(1000))
                Log.Info($"writer: released at rev {revision?.ToString() ?? "-"}");
        }
    }

    /// <summary>
    /// First run picks the data folder. Then data.json is loaded, with the on-load checks of
    /// Unreadable file → recovery, divergence → ask, conflict copies → notice. False: quitting.
    /// </summary>
    private static async Task<bool> LoadDataAsync()
    {
        await Window.WhenLoaded;
        var root = Window.XamlRoot;
        var machine = Data.Machine;
        if (machine.DataFolder is null)
        {
            machine.DataFolder = await DataDialogs.ChooseDataFolderAsync(root, Window.AppWindow.Id, AppPaths.DefaultDataFolder);
            machine.Save(AppPaths.MachineState);
            Log.Info($"first run: data folder {machine.DataFolder}");
        }
        var folder = machine.DataFolder;

        while (true)
        {
            try
            {
                // A folder this PC has saved to before but that's gone now is most likely a drive that isn't there yet.
                if (!Directory.Exists(folder) && File.Exists(Path.Combine(AppPaths.LocalRoot, "last-written.json")))
                    throw new DirectoryNotFoundException($"{folder} can't be found.");
                if (await OpenAsync(root, folder)) break;
                Window.Close();
                return false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) // nothing wrong with the data itself
            {
                Log.Error("data: folder not available", e);
                if (!await DataDialogs.RetryFolderAsync(root, folder, e.Message)) { Window.Close(); return false; }
            }
        }
        Log.Info($"startup processStart->dataLoaded {Log.SinceProcessStart()} ms");
        return true;
    }

    /// <summary>False: the data is damaged and the user chose to quit.</summary>
    private static async Task<bool> OpenAsync(XamlRoot root, string folder)
    {
        try { Data.Open(folder); }
        catch (DataFileException e)
        {
            Log.Error("data: load failed", e);
            if (!await RecoverAsync(root, e)) return false;
        }

        if (Data.Store!.CheckDivergence() is { } divergence)
        {
            Log.Info($"data: divergence: mine rev {divergence.Mine.Revision}, current {DataService.Describe(divergence.Current)}");
            if (await DataDialogs.RestoreMineAsync(root, divergence, folder)) Data.RestoreMine();
            else Data.UseCurrentData();
        }
        return true;
    }

    private static async Task<bool> RecoverAsync(XamlRoot root, DataFileException error)
    {
        var store = Data.Store!;
        var snapshot = store.ListSnapshots().FirstOrDefault(s => Readable(s.Path) is not null);
        var lastWritten = Readable(store.LastWrittenPath);
        var choice = await DataDialogs.RecoverAsync(root, error, store.DataFolder, snapshot, lastWritten);
        if (choice == DataDialogs.Recovery.Quit) return false;
        Data.RecoverFrom(choice == DataDialogs.Recovery.Snapshot ? snapshot!.Path : store.LastWrittenPath);
        return true;

        static DataHeader? Readable(string path)
        {
            try { return DataStore.ReadFile(path).Header; }
            catch (Exception e) when (e is DataFileException or IOException or UnauthorizedAccessException) { return null; }
        }
    }

    private static string? Option(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static async Task ReadFromTrayAsync(IpcChannel tray)
    {
        await foreach (var message in tray.ReadAllAsync())
        {
            switch (message)
            {
                case Hello hello:
                    Log.Info($"hello from tray pid {hello.Pid}");
                    break;
                case StartupInfo startup:
                    StartupReceived?.Invoke(startup);
                    break;
                case WriterGranted granted:
                    Log.Info($"writer: granted by tray at rev {granted.Revision?.ToString() ?? "-"}");
                    _writerGranted.TrySetResult();
                    break;
                case OpenDashboard:
                    Window.BringToFront();
                    break;
                case OpenTask open:
                    Window.BringToFront();
                    WhenLoaded(() => Window.OpenTask(open.TaskId, open.Time ? Guid.Empty : null));
                    break;
                case TimerCommand command:
                    WhenLoaded(() => Apply(command));
                    break;
                case Shutdown:
                    Log.Info("shutdown requested by tray");
                    Window.Close();
                    break;
            }
        }
        Log.Info("tray disconnected");
    }
}
