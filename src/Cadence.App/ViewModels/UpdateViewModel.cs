using System.ComponentModel;
using System.Diagnostics;
using Cadence.Core;
using Cadence.Core.Logging;
using Cadence.Core.Updates;
using Cadence.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Controls;
using Windows.Win32;
using Windows.Win32.System.Diagnostics.Debug;

namespace Cadence.ViewModels;

public enum UpdateStep { Idle, Checking, Available, Downloading, Ready, Installing }

/// <summary>
/// Settings → About: check for a new version, download it, install it. The installer closes us and opens the dashboard again;
/// <see cref="MainViewModel.ReportUpdate"/> then says how it went.
/// </summary>
public sealed partial class UpdateViewModel(DataService data, MainViewModel main) : ObservableObject
{
    private static readonly Version Current = typeof(App).Assembly.GetName().Version is { } v ? new(v.Major, v.Minor, v.Build) : new(0, 0, 0);
    private readonly Updater _updater = Updater.Create(Current);
    private CancellationTokenSource? _cancel;
    private Release? _release;
    private FileStream? _installer;

    public static string Version => $"Version {Current}";

    /// <summary>Whether the update can start by itself after the download: false when the user went on with something else.</summary>
    public Func<bool> IsWaitedFor { get; set; } = () => false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRelease), nameof(Title), nameof(Detail), nameof(IsWorking), nameof(IsDownloading), nameof(IsIndeterminate), nameof(ShowDownload), nameof(ShowInstall))]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand))]
    public partial UpdateStep Step { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Detail), nameof(Percent))]
    public partial long Received { get; set; }

    public bool HasRelease => Step != UpdateStep.Idle;
    public bool IsWorking => Step is UpdateStep.Checking or UpdateStep.Downloading or UpdateStep.Installing;
    public bool IsDownloading => Step == UpdateStep.Downloading;
    public bool IsIndeterminate => Step is UpdateStep.Checking or UpdateStep.Installing;
    public bool ShowDownload => Step == UpdateStep.Available;
    public bool ShowInstall => Step == UpdateStep.Ready;
    public double Percent => _release is null ? 0 : 100.0 * Received / _release.Size;
    public string Notes => _release?.Notes ?? "";

    public string Title => Step switch
    {
        UpdateStep.Checking => "Checking for updates…",
        UpdateStep.Available => $"Cadence {_release!.Version} is available",
        UpdateStep.Downloading => $"Downloading Cadence {_release!.Version}…",
        UpdateStep.Ready => $"Cadence {_release!.Version} is ready to install",
        UpdateStep.Installing => $"Installing Cadence {_release!.Version}…",
        _ => "",
    };

    public string Detail => Step switch
    {
        UpdateStep.Available => $"{Megabytes(_release!.Size)} MB. Cadence closes for a moment and opens again; a running timer goes on.",
        UpdateStep.Downloading => $"{Megabytes(Received)} of {Megabytes(_release!.Size)} MB",
        UpdateStep.Ready => "Cadence closes for a moment and opens again; a running timer goes on.",
        UpdateStep.Installing => "Cadence closes and opens again by itself.",
        _ => "",
    };

    // The answer to the last thing asked, if it wasn't a new version.
    [ObservableProperty]
    public partial bool HasMessage { get; set; }
    [ObservableProperty]
    public partial string MessageTitle { get; set; } = "";
    [ObservableProperty]
    public partial string Message { get; set; } = "";
    [ObservableProperty]
    public partial InfoBarSeverity Severity { get; set; }

    private bool CanCheck => Step is UpdateStep.Idle or UpdateStep.Available;

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAsync()
    {
        HasMessage = false;
        main.Dismiss("update"); // of the attempt before
        Step = UpdateStep.Checking;
        try
        {
            _release = await _updater.CheckAsync();
            Log.Info($"update: latest release {(_release is null ? "is not newer" : _release.Version)}");
            OnPropertyChanged(nameof(Notes));
            Step = _release is null ? UpdateStep.Idle : UpdateStep.Available;
            if (_release is null) Tell("You're up to date", $"Cadence {Current} is the newest version.", InfoBarSeverity.Success);
        }
        catch (UpdateException e)
        {
            Step = UpdateStep.Idle;
            Tell(e);
        }
    }

    [RelayCommand]
    private async Task DownloadAsync()
    {
        if (Step != UpdateStep.Available || _release is not { } release) return;
        HasMessage = false;
        Received = 0;
        Step = UpdateStep.Downloading;
        using var cancel = _cancel = new CancellationTokenSource();
        try
        {
            _installer = await _updater.DownloadAsync(release, total => Received = total, cancel.Token);
        }
        catch (Exception e) when (e is UpdateException or OperationCanceledException)
        {
            Step = UpdateStep.Available;
            if (e is UpdateException failed) Tell(failed);
            else Log.Info("update: download cancelled");
            return;
        }
        finally { _cancel = null; }
        Log.Info($"update: downloaded and checked {_installer.Name}");
        Step = UpdateStep.Ready;
        if (IsWaitedFor()) await InstallAsync();
        else main.Show(new Notice
        {
            Key = "update",
            Title = Title,
            Message = Detail,
            PrimaryText = "Install now",
            PrimaryCommand = InstallCommand,
        });
    }

    [RelayCommand]
    private void Cancel() => _cancel?.Cancel();

    /// <summary>Starts the installer, silently. When it works, this process ends before the installer does.</summary>
    [RelayCommand]
    private async Task InstallAsync()
    {
        if (Step != UpdateStep.Ready || _installer is not { } installer || _release is not { } release) return;
        main.Dismiss("update");
        HasMessage = false;
        if (data.ConflictPending)
        {
            Tell("Not yet", "First choose which version of your data to keep, in the notice at the bottom. Then install the update.", InfoBarSeverity.Warning);
            return;
        }
        data.Flush();
        Step = UpdateStep.Installing;
        var reason = "The installer closed before it was done.";
        try
        {
            Remember(release.Version.ToString());
            using var setup = await Task.Run(() => Start(installer.Name));
            Log.Info($"update: started the installer, pid {setup.Id}");
            await setup.WaitForExitAsync();
            Log.Error($"update: the installer ended with exit code {setup.ExitCode} and we still run");
            reason = $"The installer stopped (code {setup.ExitCode}).";
        }
        catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException)
        {
            Log.Error("update: couldn't start the installer", e);
            // .NET's own text has the full paths in it; this is what Windows says.
            reason = e is Win32Exception windows ? $"Windows couldn't start the installer: {new Win32Exception(windows.NativeErrorCode).Message.Replace("%1", "the file").TrimEnd('.')}." : e.Message;
        }
        try { Remember(null); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("update: machine.json", e); }
        installer.Dispose();
        _installer = null;
        _updater.CleanUp();
        Step = UpdateStep.Available;
        Tell("The update wasn't installed", $"{reason} You still have version {Current}, and your data is as it was.", InfoBarSeverity.Error);
    }

    /// <summary>Not on the UI thread: a virus scanner can hold this up.</summary>
    private static unsafe Process Start(string file)
    {
        // A file Windows can't run gives an error, not a message box of Windows that waits for an answer.
        THREAD_ERROR_MODE before;
        PInvoke.SetThreadErrorMode(THREAD_ERROR_MODE.SEM_FAILCRITICALERRORS, &before);
        try
        {
            return Process.Start(new ProcessStartInfo(file)
            {
                ArgumentList = { "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", $"/LOG={Path.Combine(AppPaths.Logs, "update.log")}" },
                WorkingDirectory = Path.GetDirectoryName(file),
            })!;
        }
        finally { PInvoke.SetThreadErrorMode(before, &before); }
    }

    /// <summary>For the dashboard that opens after the update.</summary>
    private void Remember(string? version)
    {
        data.Machine.UpdatingTo = version;
        data.Machine.Save(AppPaths.MachineState);
    }

    /// <summary>
    /// After loading: how an update went that closed the previous dashboard. Later, when the installer has surely ended, its
    /// download is removed, and what a closed dashboard left of one.
    /// </summary>
    internal async Task AfterStartAsync()
    {
        if (data.Machine.UpdatingTo is { } wanted)
        {
            var done = System.Version.TryParse(wanted, out var version) && Current >= version;
            Log.Info($"update: to {wanted} {(done ? "done" : "failed")}, this is {Current}");
            main.ReportUpdate(done, Current, wanted);
            try { Remember(null); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("update: machine.json", e); }
        }
        await Task.Delay(TimeSpan.FromSeconds(30));
        if (_cancel is null && _installer is null) await Task.Run(_updater.CleanUp);
    }

    private void Tell(UpdateException e)
    {
        Log.Info($"update: {e.Title}. {e.Message}{(e.InnerException is { } inner ? $" ({inner.GetType().Name}: {inner.Message})" : "")}");
        Tell(e.Title, e.Message, e.IsError ? InfoBarSeverity.Error : InfoBarSeverity.Informational);
    }

    private void Tell(string title, string message, InfoBarSeverity severity)
    {
        (MessageTitle, Message, Severity, HasMessage) = (title, message, severity, true);
        // The user may have closed Settings during the download.
        if (!IsWaitedFor()) main.Show(new Notice { Key = "update", Title = title, Message = message, Severity = severity });
    }

    private static string Megabytes(long bytes) => (bytes / 1e6).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
}
