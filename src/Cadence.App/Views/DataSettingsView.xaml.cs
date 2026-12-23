using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Cadence.ViewModels;

namespace Cadence.Views;

public sealed partial class DataSettingsView : UserControl
{
    public DataSettingsView(DataSettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        viewModel.Confirm = (title, text, yes) => DataDialogs.ConfirmAsync(XamlRoot, title, text, yes);
        viewModel.PickFolder = async () =>
            (await new FolderPicker(App.Window.AppWindow.Id) { Title = "Choose the data folder" }.PickSingleFolderAsync())?.Path;
        InitializeComponent();
    }

    public DataSettingsViewModel ViewModel { get; }
}
