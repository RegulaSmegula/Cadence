using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Cadence.ViewModels;

namespace Cadence.Views;

/// <summary>The launcher's tiles: click to open, right-click for the menu, drag to reorder.</summary>
public sealed partial class LauncherGrid : UserControl
{
    private LaunchersViewModel? _launchers;

    public LauncherGrid() => InitializeComponent();

    public LaunchersViewModel? Launchers
    {
        get => _launchers;
        set { _launchers = value; Bindings.Update(); }
    }

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (((LauncherTileViewModel)e.ClickedItem).Id is { } id) _ = Launchers!.OpenAsync(id);
        else App.Window.EditLauncher(null);
    }

    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (Menus.ItemAt<LauncherTileViewModel>(Tiles, e.OriginalSource) is not ({ Id: { } id }, { } container)) return;
        var menu = new MenuFlyout();
        menu.Items.Add(Menus.Item("Edit", "\uE70F", () => App.Window.EditLauncher(id)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Menus.Item("Delete", "\uE74D", () => Delete(id)));
        Menus.Show(menu, container, e);
    }

    private static void Delete(Guid id)
    {
        if (App.Data.Data.Launchers.Find(l => l.Id == id) is not { } launcher) return;
        App.Data.Data.Launchers.Remove(launcher);
        App.Data.MarkChanged();
        App.Window.ViewModel.ShowDeleted($"“{launcher.Title}”");
    }

    private void OnDragItemsStarting(object sender, DragItemsStartingEventArgs e) => e.Cancel = ((LauncherTileViewModel)e.Items[0]).IsAdd;

    private void OnDragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args) => Launchers!.SaveOrder();
}
