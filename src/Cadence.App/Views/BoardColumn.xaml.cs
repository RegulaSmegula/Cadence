using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Cadence.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace Cadence.Views;

/// <summary>One column of the sprint board. View concerns only: the add field, and drag and drop.</summary>
public sealed partial class BoardColumn : UserControl
{
    /// <summary>The card being dragged; drags only happen within this window.</summary>
    private static TaskCardViewModel? s_dragged;
    /// <summary>The column under the pointer during a drag.</summary>
    private static BoardColumn? s_over;
    /// <summary>Runs while a card is held near the top or bottom: DragOver only comes when the pointer moves.</summary>
    private readonly DispatcherTimer _scroll = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private double _dragY;

    internal BoardColumn(BoardColumnViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        _scroll.Tick += (_, _) => ScrollNearEdge();
        Unloaded += (_, _) => _scroll.Stop();
    }

    public BoardColumnViewModel ViewModel { get; }

    internal static bool IsDragging => s_dragged is not null;

    /// <summary>The page scrolled under a pointer that is held still.</summary>
    internal static void PageScrolled(double by)
    {
        if (s_over is not { } column) return;
        column._dragY += by;
        column.ShowDropLine(column.GapAt(column._dragY));
    }

    private void OnCardClick(object sender, ItemClickEventArgs e) => App.Window.OpenTask(((TaskCardViewModel)e.ClickedItem).Id);

    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (Menus.ItemAt<TaskCardViewModel>(Cards, e.OriginalSource) is var (card, container)) Menus.Show(TaskMenu.Create([card.Id]), container, e);
    }

    // ---------------------------------------------------------------- add field

    private void OnAddLoaded(object sender, RoutedEventArgs e) => ((TextBox)sender).Focus(FocusState.Programmatic);

    private void OnAddKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            ViewModel.Add();
            ((TextBox)sender).ClearUndoRedoHistory(); // so Ctrl+Z takes back the added item, not the emptied field
        }
        else if (e.Key == VirtualKey.Escape) { ViewModel.NewTask = ""; ViewModel.IsAdding = false; }
        else return;
        e.Handled = true;
    }

    /// <summary>Leaving the field keeps what was typed.</summary>
    private void OnAddLostFocus(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.IsAdding) return;
        ViewModel.Add();
        ViewModel.IsAdding = false;
    }

    // ---------------------------------------------------------------- drag and drop

    private void OnDragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        s_dragged = (TaskCardViewModel)e.Items[0];
        e.Data.RequestedOperation = DataPackageOperation.Move;
    }

    private void OnDragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args) => s_dragged = null;

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (s_dragged is null || !ViewModel.CanEdit) return;
        s_over = this;
        _dragY = e.GetPosition(Cards).Y;
        ShowDropLine(GapAt(_dragY));
        if (_dragY < 32 || _dragY > Cards.ActualHeight - 32) _scroll.Start();
        else _scroll.Stop();
        DropHighlight.Visibility = Visibility.Visible;
        e.AcceptedOperation = DataPackageOperation.Move;
        e.DragUIOverride.IsCaptionVisible = false;
        e.DragUIOverride.IsGlyphVisible = false;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        EndDragOver();
        if (s_dragged is { } card && ViewModel.CanEdit) ViewModel.Drop(card, GapAt(e.GetPosition(Cards).Y));
    }

    private void OnDragLeave(object sender, DragEventArgs e) => EndDragOver();

    private void EndDragOver()
    {
        _scroll.Stop();
        if (s_over == this) s_over = null;
        DropLine.Visibility = DropHighlight.Visibility = Visibility.Collapsed;
    }

    /// <summary>The gap nearest to <paramref name="y"/>. Cards scrolled far out of view have no container; they're skipped.</summary>
    private int GapAt(double y)
    {
        for (var i = 0; i < ViewModel.Cards.Count; i++)
            if (Cards.ContainerFromIndex(i) is FrameworkElement card && y < Top(card) + card.ActualHeight / 2) return i;
        return ViewModel.Cards.Count;
    }

    private double Top(FrameworkElement card) => card.TransformToVisual(Cards).TransformPoint(default).Y;

    private void ShowDropLine(int gap)
    {
        var y = 3.0;
        if (Cards.ContainerFromIndex(gap) is FrameworkElement below) y = Top(below);
        else if (gap > 0 && Cards.ContainerFromIndex(gap - 1) is FrameworkElement last) y = Top(last) + last.ActualHeight + 6;
        Canvas.SetTop(DropLine, Math.Clamp(y - 4, 0, Math.Max(0, Cards.ActualHeight - 2))); // the middle of the 6 px between cards
        DropLine.Width = Cards.ActualWidth;
        DropLine.Visibility = Visibility.Visible;
    }

    private void ScrollNearEdge()
    {
        if (s_dragged is null) { EndDragOver(); return; } // the drag was cancelled
        DependencyObject d = Cards;
        while (d is not ScrollViewer && VisualTreeHelper.GetChildrenCount(d) > 0) d = VisualTreeHelper.GetChild(d, 0);
        if (d is not ScrollViewer viewer) return;
        viewer.ChangeView(null, viewer.VerticalOffset + (_dragY < 32 ? -6 : 6), null, disableAnimation: true);
        ShowDropLine(GapAt(_dragY));
    }
}
