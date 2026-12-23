using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Cadence.Services;
using Cadence.ViewModels;
using Windows.System;

namespace Cadence.Views;

public sealed partial class ProjectEditView : UserControl
{
    internal ProjectEditView(ProjectEditViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public ProjectEditViewModel ViewModel { get; }

    private async void OnChooseImage(object sender, RoutedEventArgs e)
    {
        if (await ImageImport.PickAsync() is { } asset) ViewModel.SetImage(asset);
    }

    private void OnNameKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || !ViewModel.SaveCommand.CanExecute(null)) return;
        e.Handled = true;
        ViewModel.SaveCommand.Execute(null);
    }
}
