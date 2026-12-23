using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Cadence.ViewModels;
using Windows.System;

namespace Cadence.Views;

public sealed partial class EpicEditView : UserControl
{
    internal EpicEditView(EpicEditViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public EpicEditViewModel ViewModel { get; }

    private void OnNameKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || !ViewModel.SaveCommand.CanExecute(null)) return;
        e.Handled = true;
        ViewModel.SaveCommand.Execute(null);
    }
}
