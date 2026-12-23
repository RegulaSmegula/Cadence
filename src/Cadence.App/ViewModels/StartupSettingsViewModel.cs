using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Windows.ApplicationModel;

namespace Cadence.ViewModels;

/// <summary>
/// Settings → Startup: the startup task of the Tray, which has to read and change it for us
/// (<see cref="Core.Ipc.SetStartup"/>). Windows keeps this per PC, so it isn't in our data, and it can change in Task
/// Manager or Windows Settings while we run.
/// </summary>
public sealed partial class StartupSettingsViewModel : ObservableObject
{
    private bool _loading;

    // One per window, for as long as the app runs, so the event is never let go.
    public StartupSettingsViewModel() => App.StartupReceived += info => Load((StartupTaskState?)info.State);

    [ObservableProperty]
    public partial bool IsOn { get; set; }

    /// <summary>False when only Windows can change it: turned off in Task Manager, or set by policy.</summary>
    [ObservableProperty]
    public partial bool CanChange { get; set; }

    [ObservableProperty]
    public partial string Detail { get; set; } = "";

    /// <summary>Turns it on or off, or only reads it (null).</summary>
    public void Ask(bool? on)
    {
        if (!App.AskStartup(on)) Load(null);
    }

    private void Load(StartupTaskState? state)
    {
        _loading = true;
        IsOn = state is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
        CanChange = state is StartupTaskState.Enabled or StartupTaskState.Disabled;
        Detail = state switch
        {
            StartupTaskState.DisabledByUser => "Turned off in Windows. Turn it on there: Settings → Apps → Startup.",
            StartupTaskState.DisabledByPolicy or StartupTaskState.EnabledByPolicy => "Managed by a policy on this PC.",
            null => "Can't be read now: the icon next to the clock isn't running.",
            _ => "Only the icon next to the clock starts; the dashboard opens when you click it. This setting is for this PC.",
        };
        _loading = false;
    }

    partial void OnIsOnChanged(bool value)
    {
        if (!_loading) Ask(value);
    }

    [RelayCommand]
    private async Task OpenWindowsSettingsAsync() =>
        await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:startupapps"));
}
