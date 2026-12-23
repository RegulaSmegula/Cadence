using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Cadence.ViewModels;

namespace Cadence.Views;

/// <summary>The Board tab of a project: the active sprint, or one picked from its name's menu or the Sprints tab.</summary>
public sealed partial class BoardTab : UserControl
{
    internal BoardTab(SprintsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        foreach (var column in viewModel.Columns) Columns.Children.Add(new BoardColumn(column));
        // As wide as the tab, but the columns keep a readable width and scroll sideways on a narrow window.
        Scroller.SizeChanged += (_, e) =>
            Columns.Width = Math.Max(e.NewSize.Width - Scroller.Padding.Left - Scroller.Padding.Right, Columns.MinWidth);
        AddHandler(PointerPressedEvent, new PointerEventHandler((_, e) => DashboardView.LeaveField(this, Scroller, e)), handledEventsToo: true);
    }

    public SprintsViewModel ViewModel { get; }

    private void OnSprintsOpening(object? sender, object e)
    {
        var items = ((MenuFlyout)sender!).Items;
        items.Clear();
        Menus.Fill(items, ViewModel.Sprints.Select(s => ($"{s.Name} · {s.StateText}", s == ViewModel.Board, (Action)(() => ViewModel.Show(s.Id)))));
    }

    private void OnStartNext(object sender, RoutedEventArgs e)
    {
        if (ViewModel.NextPlanned is { } next) Start(next);
        else App.Window.EditSprint(ViewModel.ProjectId, null, start: true);
    }

    private void OnStart(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Board is { } sprint) Start(sprint.Id);
    }

    private void Start(Guid sprint)
    {
        SprintMenu.Start(sprint);
        DashboardView.TakeFocus(Scroller); // the button is gone; focus would jump to the close button
    }

    private void OnComplete(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Board is { } sprint) App.Window.CompleteSprint(sprint.Id);
    }

    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Board is { } sprint) SprintMenu.Create(sprint.Id).ShowAt(MoreButton);
    }
}
