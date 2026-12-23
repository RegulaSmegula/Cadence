using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Cadence.ViewModels;
using Windows.System;

namespace Cadence.Views;

/// <summary>The flyout to change or add a session of the time log.</summary>
public sealed partial class SessionEditor : UserControl
{
    private SessionEditor(SessionEditViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public SessionEditViewModel ViewModel { get; }

    /// <param name="end">Start in the End field: that is what needs correcting after an auto-stop.</param>
    internal static void Show(SessionEditViewModel viewModel, FrameworkElement target, bool end)
    {
        var editor = new SessionEditor(viewModel);
        var flyout = new Flyout { Content = editor, Placement = FlyoutPlacementMode.Bottom, ShouldConstrainToRootBounds = true };
        viewModel.Closed += flyout.Hide;
        flyout.Opened += (_, _) => (end ? editor.EndBox : editor.StartBox).Focus(FocusState.Programmatic);
        flyout.ShowAt(target);
    }

    private void OnTimeGotFocus(object sender, RoutedEventArgs e) => ((TextBox)sender).SelectAll();

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || e.OriginalSource is not TextBox) return;
        if (ViewModel.SaveCommand.CanExecute(null)) ViewModel.SaveCommand.Execute(null);
        e.Handled = true;
    }
}
