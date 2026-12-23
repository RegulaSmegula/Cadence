using Microsoft.UI.Xaml.Controls;
using Cadence.ViewModels;

namespace Cadence.Views;

public sealed partial class StartupSettingsView : UserControl
{
    public StartupSettingsView()
    {
        InitializeComponent();
        // Every time the page is shown: it can have been changed in Windows.
        Loaded += (_, _) => ViewModel.Ask(null);
    }

    public StartupSettingsViewModel ViewModel { get; } = new();
}
