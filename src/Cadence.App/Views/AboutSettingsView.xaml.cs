using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Cadence.Core;

namespace Cadence.Views;

/// <summary>Settings → About.</summary>
public sealed partial class AboutSettingsView : UserControl
{
    public AboutSettingsView() => InitializeComponent();

    private string AppName { get; } = AppPaths.DisplayName;
    private string Version { get; } = $"Version {typeof(App).Assembly.GetName().Version?.ToString(3)}";
    private string Logs { get; } = AppPaths.Logs;

    private async void OnOpenLogs(object sender, RoutedEventArgs e) =>
        await Windows.System.Launcher.LaunchFolderPathAsync(AppPaths.Logs);
}
