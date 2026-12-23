using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Cadence.Core.Model;
using Cadence.ViewModels;

namespace Cadence.Views;

/// <summary>The Epics tab of a project.</summary>
public sealed partial class EpicsTab : UserControl
{
    private readonly ProjectView _owner;

    internal EpicsTab(ProjectView owner)
    {
        _owner = owner;
        InitializeComponent();
    }

    public ProjectViewModel ViewModel => _owner.ViewModel;

    /// <summary>Scrolls to an epic and shows the focus rectangle on it, once the tab is loaded.</summary>
    internal void FocusOn(Guid id)
    {
        if (IsLoaded) Focus();
        else Loaded += OnLoaded;

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            Loaded -= OnLoaded;
            Focus();
        }

        void Focus()
        {
            // Low: after the overlay has put focus on its first control.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (ViewModel.Epics.FirstOrDefault(v => v.Id == id) is not { } epic) return;
                Cards.ScrollIntoView(epic);
                Cards.UpdateLayout();
                (Cards.ContainerFromItem(epic) as Control)?.Focus(FocusState.Keyboard);
            });
        }
    }

    /// <summary>The due date stands out more the closer it is; styles, so the colours follow the theme.</summary>
    public static Style DueStyle(DueState state) => (Style)Application.Current.Resources[state switch
    {
        DueState.Overdue => "OverdueTextStyle",
        DueState.Soon => "DueSoonTextStyle",
        DueState.Normal => "BodyStrongTextBlockStyle",
        _ => "HintTextStyle",
    }];

    private void OnNewEpic(object sender, RoutedEventArgs e) => App.Window.EditEpic(ViewModel.Id, null);

    private void OnEpicClick(object sender, ItemClickEventArgs e) => _owner.ShowBacklogOf(((EpicViewModel)e.ClickedItem).Id);

    private void OnReordered(ListViewBase sender, DragItemsCompletedEventArgs args) => ViewModel.SaveEpicOrder();

    private void OnOpenClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is EpicViewModel epic) App.Window.OpenEpicDetail(epic.Id);
    }

    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is EpicViewModel epic) Menu(epic.Id).ShowAt((FrameworkElement)sender);
    }

    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (Menus.ItemAt<EpicViewModel>(Cards, e.OriginalSource) is var (epic, container)) Menus.Show(Menu(epic.Id), container, e);
    }

    private MenuFlyout Menu(Guid id) => new()
    {
        Items =
        {
            Menus.Item("Open", "\uE8A7", () => App.Window.OpenEpicDetail(id)),
            Menus.Item("Show tasks", "\uE8FD", () => _owner.ShowBacklogOf(id)),
            Menus.Item("Edit", "\uE70F", () => App.Window.EditEpic(ViewModel.Id, id)),
            new MenuFlyoutSeparator(),
            Menus.Item("Delete", "\uE74D", () => Delete(id)),
        },
    };

    private static void Delete(Guid id)
    {
        if (App.Data.Data.Epics.Find(e => e.Id == id) is not { } epic) return;
        ProjectList.Delete(App.Data.Data, epic, DateTimeOffset.UtcNow); // its tasks stay in the project, without an epic
        App.Data.MarkChanged();
        App.Window.ViewModel.ShowDeleted($"“{epic.Name}”");
    }
}
