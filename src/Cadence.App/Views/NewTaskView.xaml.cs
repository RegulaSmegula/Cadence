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
        // WasKeyDown: still held from the Enter in the task picker that opened this form.
        if (e.Key != VirtualKey.Enter || e.KeyStatus.WasKeyDown || !ViewModel.SaveCommand.CanExecute(null)) return;
        e.Handled = true;
        ViewModel.SaveCommand.Execute(null);
    }
}
