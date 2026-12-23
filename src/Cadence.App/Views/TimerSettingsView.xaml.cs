using Microsoft.UI.Xaml.Controls;
using Cadence.ViewModels;

namespace Cadence.Views;

public sealed partial class TimerSettingsView : UserControl
{
    public TimerSettingsView(TimerSettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public TimerSettingsViewModel ViewModel { get; }
}
