using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Cadence.Core.Model;
using Cadence.ViewModels;
using Windows.ApplicationModel.DataTransfer;

namespace Cadence.Views;

/// <summary>One day of the week planner. View concerns only: the hover button, and drag and drop.</summary>
public sealed partial class PlannerDay : UserControl
{
    /// <summary>The card being dragged; drags only happen within this window.</summary>
    private static TaskCardViewModel? s_dragged;
    private PlannerDayViewModel? _day;
    private bool _pointerOver;

    public PlannerDay() => InitializeComponent();

    public PlannerDayViewModel? Day
    {
        get => _day;
        set { _day = value; Bindings.Update(); }
    }

    /// <summary>Styles, so the colours follow the theme.</summary>
    public static Style ChipStyle(DueState state) => (Style)Application.Current.Resources[$"PlannerChip{Variant(state)}Style"];
    public static Style ChipTextStyle(DueState state) => (Style)Application.Current.Resources[$"PlannerChip{Variant(state)}TextStyle"];
    private static string Variant(DueState state) => state is DueState.Soon or DueState.Overdue ? state.ToString() : "";

    // ---------------------------------------------------------------- "+"

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e) => ShowAdd(true);

    private void OnPointerLeft(object sender, PointerRoutedEventArgs e) => ShowAdd(false);

    private void OnAddFocusChanged(object sender, RoutedEventArgs e) => ShowAdd(_pointerOver);

    private void ShowAdd(bool pointerOver)
    {
        _pointerOver = pointerOver;
        AddButton.Opacity = pointerOver || AddButton.FocusState == FocusState.Keyboard ? 1 : 0;
    }

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        if (Day is { } day) TaskPicker.Show(day.CreatePicker(), AddButton);
    }

    // ---------------------------------------------------------------- cards

    private void OnCardClick(object sender, ItemClickEventArgs e) => App.Window.OpenTask(((TaskCardViewModel)e.ClickedItem).Id);

    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (Menus.ItemAt<TaskCardViewModel>(Cards, e.OriginalSource) is var (card, container)) Menus.Show(TaskMenu.Create([card.Id]), container, e);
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
        if (s_dragged is null) return;
        ShowDropLine(GapAt(e.GetPosition(Cards).Y));
        DropHighlight.Visibility = Visibility.Visible;
        e.AcceptedOperation = DataPackageOperation.Move;
        e.DragUIOverride.IsCaptionVisible = false;
        e.DragUIOverride.IsGlyphVisible = false;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        EndDragOver();
        if (s_dragged is { } card) Day?.Drop(card, GapAt(e.GetPosition(Cards).Y));
    }

    private void OnDragLeave(object sender, DragEventArgs e) => EndDragOver();

    private void EndDragOver() => DropLine.Visibility = DropHighlight.Visibility = Visibility.Collapsed;

    /// <summary>The gap nearest to <paramref name="y"/>: above the first card whose middle is below it.</summary>
    private int GapAt(double y)
    {
        var count = Day?.Cards.Count ?? 0;
        for (var i = 0; i < count; i++)
            if (Cards.ContainerFromIndex(i) is FrameworkElement card && y < Top(card) + card.ActualHeight / 2) return i;
        return count;
    }

    private double Top(FrameworkElement card) => card.TransformToVisual(Cards).TransformPoint(default).Y;

    private void ShowDropLine(int gap)
    {
        var y = 3.0;
        if (Cards.ContainerFromIndex(gap) is FrameworkElement below) y = Top(below);
        else if (gap > 0 && Cards.ContainerFromIndex(gap - 1) is FrameworkElement last) y = Top(last) + last.ActualHeight + 6;
        Canvas.SetTop(DropLine, y - 4); // the middle of the 6 px between cards
        DropLine.Width = Cards.ActualWidth;
        DropLine.Visibility = Visibility.Visible;
    }
}
