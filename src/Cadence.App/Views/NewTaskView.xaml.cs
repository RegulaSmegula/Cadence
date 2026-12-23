using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Cadence.ViewModels;
using Windows.System;

namespace Cadence.Views;

public sealed partial class NewTaskView : UserControl
{
    internal NewTaskView(NewTaskViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public NewTaskViewModel ViewModel { get; }

    private void OnTitleKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || !ViewModel.SaveCommand.CanExecute(null)) return;
        e.Handled = true;
        ViewModel.SaveCommand.Execute(null);
    }
}
