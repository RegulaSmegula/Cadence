using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Cadence.Core;
using Windows.ApplicationModel;

namespace Cadence.Views;

/// <summary>Settings → About.</summary>
public sealed partial class AboutSettingsView : UserControl
{
    public AboutSettingsView() => InitializeComponent();

    private string AppName { get; } = Package.Current.DisplayName;
    private string Version { get; } = Package.Current.Id.Version is var v ? $"Version {v.Major}.{v.Minor}.{v.Build}.{v.Revision}" : "";
    private string Logs { get; } = AppPaths.Logs;

    private async void OnOpenLogs(object sender, RoutedEventArgs e) =>
        await Windows.System.Launcher.LaunchFolderPathAsync(AppPaths.Logs);
}
