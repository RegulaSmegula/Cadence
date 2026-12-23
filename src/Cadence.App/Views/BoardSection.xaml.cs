using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Cadence.ViewModels;

namespace Cadence.Views;

/// <summary>The board on the project page: the active sprint, or one picked from its name's menu or the Sprints section.</summary>
public sealed partial class BoardSection : UserControl
{
    internal BoardSection(SprintsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        foreach (var column in viewModel.Columns) Columns.Children.Add(new BoardColumn(column));
        // As wide as the page, but the columns keep a readable width and scroll sideways on a narrow window.
        _pageScroll.Tick += (_, _) => ScrollPage();
        Unloaded += (_, _) => _pageScroll.Stop();
        Columns.AddHandler(PointerWheelChangedEvent, new PointerEventHandler(OnWheel), handledEventsToo: true);
        AllowDrop = true; // or it doesn't get the event; nothing is accepted outside the columns
        AddHandler(DragOverEvent, new DragEventHandler(OnDragOver), handledEventsToo: true);
        Scroller.SizeChanged += (_, e) => Columns.Width = Math.Max(e.NewSize.Width, Columns.MinWidth);
    }

    public SprintsViewModel ViewModel { get; }

    /// <summary>Runs while a card is held near the top or bottom of the page and the board goes on there.</summary>
    private readonly DispatcherTimer _pageScroll = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private double _step;
    private double _wheelTo;
    private long _wheelAt;

    private ScrollViewer? Page
    {
        get
        {
            for (DependencyObject d = this; field is null && VisualTreeHelper.GetParent(d) is { } parent; d = parent) field = parent as ScrollViewer;
            return field;
        }
    }

    /// <summary>
    /// The page mustn't stop at the board. Columns that don't fit scroll sideways, and a ScrollViewer that can only do that takes the
    /// mouse wheel for it; a long column keeps the wheel when it's at its end. Both go to the page here, at the page's own speed.
    /// Shift and a sideways wheel do scroll the columns sideways.
    /// </summary>
    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        var wheel = e.GetCurrentPoint(this).Properties;
        if ((Scroller.ScrollableWidth == 0 && !e.Handled) || wheel.IsHorizontalMouseWheel || e.KeyModifiers.HasFlag(VirtualKeyModifiers.Shift) || Page is not { } page) return;
        for (var d = e.OriginalSource as DependencyObject; d is not null && d != Columns; d = VisualTreeHelper.GetParent(d))
            if (d is ScrollViewer cards && (wheel.MouseWheelDelta > 0 ? cards.VerticalOffset > 0 : cards.VerticalOffset < cards.ScrollableHeight)) return;
        e.Handled = true;
        // Fast turns add up: the page is still on its way to where the one before it goes.
        if (Environment.TickCount64 - _wheelAt > 250) _wheelTo = page.VerticalOffset;
        _wheelAt = Environment.TickCount64;
        _wheelTo = Math.Clamp(_wheelTo - wheel.MouseWheelDelta / 120.0 * 0.15 * page.ViewportHeight, 0, page.ScrollableHeight);
        page.ChangeView(null, _wheelTo, null);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (!BoardColumn.IsDragging) return;
        if (Page is not { } page) return;
        var y = e.GetPosition(page).Y;
        _step = y < 48 ? -8 : y > page.ActualHeight - 48 ? 8 : 0;
        if (_step == 0) _pageScroll.Stop();
        else _pageScroll.Start();
    }

    private void ScrollPage()
    {
        if (Page is not { } page) return;
        var top = TransformToVisual(page).TransformPoint(default).Y;
        if (!BoardColumn.IsDragging || (_step < 0 ? top >= 8 : top + ActualHeight <= page.ActualHeight - 8)) { _pageScroll.Stop(); return; }
        page.ChangeView(null, page.VerticalOffset + _step, null, disableAnimation: true);
        BoardColumn.PageScrolled(_step);
    }

    /// <summary>A column is as tall as its cards until the board fills the page; from there on its cards scroll in the column.</summary>
    internal void FitTo(double pageHeight) => Columns.MaxHeight = Math.Max(320, pageHeight - 140);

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
