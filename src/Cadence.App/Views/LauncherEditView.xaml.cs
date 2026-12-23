using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Windows.Storage.Pickers;
using Cadence.ViewModels;
using Windows.System;

namespace Cadence.Views;

public sealed partial class LauncherEditView : UserControl
{
    internal LauncherEditView(LauncherEditViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public LauncherEditViewModel ViewModel { get; }

    /// <summary>The Start menu's shortcuts: easier to find than an .exe. The picker gives the shortcut's target (without its arguments).</summary>
    private void OnBrowseApp(object sender, RoutedEventArgs e) =>
        PickFile("Choose an app", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"));

    private void OnBrowseFile(object sender, RoutedEventArgs e) => PickFile("Choose a file", null);

    private async void PickFile(string title, string? folder)
    {
        var picker = new FileOpenPicker(App.Window.AppWindow.Id) { Title = title };
        if (folder is not null) picker.SuggestedFolder = folder; // SuggestedStartFolder only counts the first time
        picker.FileTypeFilter.Add("*");
        if (await picker.PickSingleFileAsync() is { } file) ViewModel.Target = file.Path;
    }

    private async void OnBrowseFolder(object sender, RoutedEventArgs e)
    {
        if (await new FolderPicker(App.Window.AppWindow.Id) { Title = "Choose a folder" }.PickSingleFolderAsync() is { } folder) ViewModel.Target = folder.Path;
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || !ViewModel.SaveCommand.CanExecute(null)) return;
        e.Handled = true;
        ViewModel.SaveCommand.Execute(null);
    }
}
