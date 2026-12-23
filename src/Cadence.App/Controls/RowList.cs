using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Cadence.ViewModels;
using Windows.System;

namespace Cadence.Controls;

/// <summary>
/// Task rows on the project page (TaskRowTemplate). An ItemsRepeater, because a ListView in a page that scrolls makes all its rows;
/// this only makes those in view. Like a list it is one tab stop, with the arrow keys to go through the rows; Space selects.
/// </summary>
public sealed partial class RowList : ItemsRepeater
{
    public RowList()
    {
        TabFocusNavigation = KeyboardNavigationMode.Once;
        PreviewKeyDown += OnKey;
    }

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is not (VirtualKey.Up or VirtualKey.Down or VirtualKey.Space) || e.OriginalSource is not UIElement source) return;
        if (e.Key == VirtualKey.Space)
        {
            // On the row itself, not on its checkbox. A button would take it for a click.
            if (source is not FrameworkElement { Tag: TaskRowViewModel { CanSelect: true } row }) return;
            row.IsSelected = !row.IsSelected;
            e.Handled = true;
            return;
        }
        DependencyObject d = source;
        while (Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(d) is { } parent && parent != this) d = parent;
        var next = GetElementIndex((UIElement)d) + (e.Key == VirtualKey.Up ? -1 : 1);
        if (next < 0 || next >= ItemsSourceView.Count) return; // the page scrolls
        var element = GetOrCreateElement(next);
        UpdateLayout();
        // A header isn't a control; its button is.
        ((element as Control) ?? FocusManager.FindFirstFocusableElement(element) as Control)?.Focus(FocusState.Keyboard);
        e.Handled = true;
    }
}
