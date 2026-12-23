using Cadence.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadence.ViewModels;

/// <summary>
/// Settings → Startup. Windows keeps this per PC, so it isn't in our data, and it can change in Task Manager or
/// Windows Settings while we run.
/// </summary>
public sealed partial class StartupSettingsViewModel : ObservableObject
{
    private bool _loading;

    [ObservableProperty]
    public partial bool IsOn { get; set; }

    /// <summary>False when only Windows can change it: turned off in Task Manager or Windows Settings.</summary>
    [ObservableProperty]
    public partial bool CanChange { get; set; }

    [ObservableProperty]
    public partial string Detail { get; set; } = "";

    public void Refresh()
    {
        var state = Autostart.Read();
        _loading = true;
        IsOn = state == Autostart.State.On;
        CanChange = state != Autostart.State.OffInWindows;
        Detail = CanChange
            ? "Only the icon next to the clock starts; the dashboard opens when you click it. This setting is for this PC."
            : "Turned off in Windows. Turn it on there: Settings → Apps → Startup.";
        _loading = false;
    }

    partial void OnIsOnChanged(bool value)
    {
        if (_loading) return;
        Autostart.Set(value);
        Refresh();
    }

    [RelayCommand]
    private async Task OpenWindowsSettingsAsync() =>
        await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:startupapps"));
}
