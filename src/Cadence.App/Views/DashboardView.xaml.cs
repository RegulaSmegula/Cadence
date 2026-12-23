using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Cadence.Core.Model;
using Cadence.ViewModels;

namespace Cadence.Views;

public sealed partial class DashboardView : UserControl
{
    public DashboardView(DashboardViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Page.AddHandler(PointerPressedEvent, new PointerEventHandler((_, e) => LeaveField(this, Page, e)), handledEventsToo: true);
        CompositionTarget.Rendering += OnFirstFrame;
    }

    private void OnFirstFrame(object? sender, object e)
    {
        CompositionTarget.Rendering -= OnFirstFrame;
        // Low: after the frame that is being made now. Together, so the row appears at once.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, async () =>
        {
            FindName(nameof(PlannerContent));
            FindName(nameof(LauncherTiles));
            await Task.Delay(2000);
            Ui.FreeMemory(); // reading and parsing the data left about twice its size
        });
    }

    /// <summary>
    /// A click on empty space doesn't move focus in WinUI, so an open add or edit field would stay open. Moving focus
    /// to <paramref name="target"/> lets the field's LostFocus close it (empty) or save it.
    /// </summary>
    internal static void LeaveField(UIElement root, Control target, PointerRoutedEventArgs e)
    {
        if (FocusManager.GetFocusedElement(root.XamlRoot) is not TextBox) return;
        for (var d = e.OriginalSource as DependencyObject; d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is TextBox) return;
        TakeFocus(target);
    }

    /// <summary>Focuses a page that Tab skips: only a tab stop can have focus, so it is one for as long as it has it.</summary>
    internal static void TakeFocus(Control target)
    {
        target.IsTabStop = true;
        target.LostFocus += OnLostFocus;
        target.Focus(FocusState.Programmatic);

        void OnLostFocus(object sender, RoutedEventArgs e)
        {
            if (e.OriginalSource != sender) return; // bubbled up from a control inside
            target.LostFocus -= OnLostFocus;
            target.IsTabStop = false;
        }
    }

    public DashboardViewModel ViewModel { get; }

    public ThisWeekViewModel ThisWeek => ViewModel.ThisWeek;

    public ProjectsViewModel Projects => ViewModel.Projects;

    public LaunchersViewModel Launchers => ViewModel.Launchers;

    public PlannerViewModel Planner => ViewModel.Planner;

    /// <summary>
    /// A horizontal ScrollViewer measures its content at infinite width; this gives the content the viewport's
    /// width instead (but at least its MinWidth), so the columns stretch on wide windows and scroll on narrow ones.
    /// </summary>
    private void FitToViewport(object sender, SizeChangedEventArgs e)
    {
        if (((ScrollViewer)sender).Content is FrameworkElement content)
            content.Width = Math.Max(e.NewSize.Width, content.MinWidth);
    }

    // ---------------------------------------------------------------- projects band

    private void OnProjectTabChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args) =>
        Projects.Tab = Enum.Parse<ProjectStatus>((string)sender.SelectedItem.Tag);

    private void OnNewProject(object sender, RoutedEventArgs e) => App.Window.EditProject(null, Projects.Tab);

    private void OnCardsPanelLoaded(object sender, RoutedEventArgs e) => SizeCards();

    private void OnCardsSizeChanged(object sender, SizeChangedEventArgs e) => SizeCards();

    /// <summary>Fills the width with cards of 280–360 px; a cell includes the 12 px gap.</summary>
    private void SizeCards()
    {
        if (ProjectCards.ItemsPanelRoot is not ItemsWrapGrid panel || ProjectCards.ActualWidth <= 0) return;
        var width = Math.Floor(ProjectCards.ActualWidth);
        var columns = Math.Ceiling(width / 372);
        if (width / columns < 292) columns = Math.Max(1, columns - 1);
        panel.ItemWidth = Math.Min(372, Math.Floor(width / columns));
        panel.ItemHeight = Math.Round((panel.ItemWidth - 12) * 6 / 16) + 12;
    }

    private void OnProjectsReordered(ListViewBase sender, DragItemsCompletedEventArgs args) => Projects.SaveOrder();

    private void OnProjectClick(object sender, ItemClickEventArgs e)
    {
        var card = (ProjectCardViewModel)e.ClickedItem;
        var view = (ProjectCards.ContainerFromItem(card) as SelectorItem)?.ContentTemplateRoot as ProjectCard;
        App.Window.OpenProject(card.Id, view?.PictureElement);
    }

    private void OnProjectContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (Menus.ItemAt<ProjectCardViewModel>(ProjectCards, e.OriginalSource) is not var (card, container)) return;
        Menus.Show(ProjectMenu.Create(card.Id), container, e);
    }
}
