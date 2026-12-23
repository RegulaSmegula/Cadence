using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Cadence.Views;

/// <summary>Context menus built when they open, so lists don't carry a menu per row.</summary>
internal static class Menus
{
    public static MenuFlyoutItem Item(string text, string? glyph, Action action, bool enabled = true)
    {
        var item = new MenuFlyoutItem { Text = text, IsEnabled = enabled };
        if (glyph is not null) item.Icon = new FontIcon { Glyph = glyph };
        item.Click += (_, _) => action();
        return item;
    }

    /// <summary>A submenu to pick one value; the current one has a check mark.</summary>
    public static MenuFlyoutSubItem Choice(string text, string glyph, IEnumerable<(string Name, bool Current, Action Pick)> choices)
    {
        var menu = new MenuFlyoutSubItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
        Fill(menu.Items, choices);
        if (menu.Items.Count == 0) menu.IsEnabled = false;
        return menu;
    }

    public static void Fill(IList<MenuFlyoutItemBase> items, IEnumerable<(string Name, bool Current, Action Pick)> choices)
    {
        foreach (var (name, current, pick) in choices)
        {
            var item = new ToggleMenuFlyoutItem { Text = name, IsChecked = current };
            item.Click += (_, _) => pick();
            items.Add(item);
        }
    }

    /// <summary>Opens a menu for a ContextRequested event: at the pointer, or at the element for the keyboard.</summary>
    public static void Show(MenuFlyout menu, UIElement element, ContextRequestedEventArgs e)
    {
        if (e.TryGetPosition(element, out var point)) menu.ShowAt(element, new FlyoutShowOptions { Position = point });
        else menu.ShowAt((FrameworkElement)element);
        e.Handled = true;
    }

    /// <summary>The list item (row) an event came from, with its container.</summary>
    public static (T Item, SelectorItem Container)? ItemAt<T>(ItemsControl list, object source) where T : class
    {
        for (var d = source as DependencyObject; d is not null && d != list; d = VisualTreeHelper.GetParent(d))
            if (d is SelectorItem container && list.ItemFromContainer(container) is T item) return (item, container);
        return null;
    }
}
