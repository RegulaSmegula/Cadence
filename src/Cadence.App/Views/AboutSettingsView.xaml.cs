using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Cadence.Core;
using Cadence.Core.Updates;
using Cadence.ViewModels;

namespace Cadence.Views;

/// <summary>Settings → About.</summary>
public sealed partial class AboutSettingsView : UserControl
{
    public AboutSettingsView(UpdateViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        viewModel.PropertyChanged += (_, e) =>
        {
            // A button that goes away would give its focus to the link below; the one that comes in its place gets it.
            if (IsLoaded && e.PropertyName == nameof(UpdateViewModel.Step)
                && FocusManager.GetFocusedElement(XamlRoot) is Button focused && (focused == DownloadButton || focused == CancelButton || focused == InstallButton))
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => (viewModel.Step switch
                {
                    UpdateStep.Available => DownloadButton,
                    UpdateStep.Downloading => CancelButton,
                    UpdateStep.Ready => InstallButton,
                    _ => null,
                })?.Focus(FocusState.Programmatic));
            // Narrator reads the title of each step.
            if (e.PropertyName == nameof(UpdateViewModel.Title) && viewModel.HasRelease)
                FrameworkElementAutomationPeer.CreatePeerForElement(StepTitle).RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            // This is the end of a long screen: without scrolling, what the button did would be out of view.
            if (IsLoaded && e.PropertyName is (nameof(UpdateViewModel.Step) or nameof(UpdateViewModel.HasMessage)))
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0 }));
        };
    }

    public UpdateViewModel ViewModel { get; }

    private string AppName { get; } = AppPaths.DisplayName;
    private string Logs { get; } = AppPaths.Logs;
    private Uri ReleasesPage { get; } = new(Updater.ReleasesPage);

    private async void OnOpenLogs(object sender, RoutedEventArgs e) =>
        await Windows.System.Launcher.LaunchFolderPathAsync(AppPaths.Logs);
}
