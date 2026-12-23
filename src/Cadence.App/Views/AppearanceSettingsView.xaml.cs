using Microsoft.UI.Xaml.Controls;
using Cadence.ViewModels;

namespace Cadence.Views;

public sealed partial class AppearanceSettingsView : UserControl
{
    public AppearanceSettingsView(AppearanceSettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public AppearanceSettingsViewModel ViewModel { get; }

    private void OnPresetClick(object sender, ItemClickEventArgs e) =>
        ViewModel.ApplyPresetCommand.Execute((GradientPresetItem)e.ClickedItem);
}
