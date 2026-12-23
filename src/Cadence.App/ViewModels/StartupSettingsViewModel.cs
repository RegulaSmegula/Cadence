using Cadence.Core;
using Cadence.Core.Storage;
using Cadence.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadence.ViewModels;

/// <summary>
/// Settings → Startup. Windows keeps "Start with Windows" per PC, so it isn't in our data, and it can change in Task Manager or
/// Windows Settings while we run.
/// </summary>
public sealed partial class StartupSettingsViewModel(MachineState machine) : ObservableObject
{
    private bool _loading;

    [ObservableProperty]
    public partial bool IsOn { get; set; }

    /// <summary>False when only Windows can change it: turned off in Task Manager or Windows Settings.</summary>
    [ObservableProperty]
    public partial bool CanChange { get; set; }

    [ObservableProperty]
    public partial string Detail { get; set; } = "";

    /// <summary>Kept, but without effect, while Cadence doesn't start with Windows.</summary>
    [ObservableProperty]
    public partial bool OpensDashboard { get; set; }

    [ObservableProperty]
    public partial string DashboardDetail { get; set; } = "";

    public void Refresh()
    {
        var state = Autostart.Read();
        _loading = true;
        IsOn = state == Autostart.State.On;
        CanChange = state != Autostart.State.OffInWindows;
        Detail = CanChange
            ? "Cadence starts when you sign in, as an icon next to the clock. This setting is for this PC."
            : "Turned off in Windows. Turn it on there: Settings → Apps → Startup.";
        OpensDashboard = machine.OpenAtStartup;
        DashboardDetail = IsOn
            ? "If your data is still syncing, it opens as soon as that's done. After 2 minutes, only the icon stays."
            : "Only when Cadence starts with Windows.";
        _loading = false;
    }

    partial void OnIsOnChanged(bool value)
    {
        if (_loading) return;
        Autostart.Set(value);
        Refresh();
    }

    partial void OnOpensDashboardChanged(bool value)
    {
        if (_loading) return;
        machine.OpenAtStartup = value;
        machine.Save(AppPaths.MachineState);
    }

    [RelayCommand]
    private async Task OpenWindowsSettingsAsync() =>
        await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:startupapps"));
}
