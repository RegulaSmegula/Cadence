using Windows.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Cadence.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace Cadence.Views;

/// <summary>
/// One day of This week. View concerns only: focus and keys of the inline fields, and drag and
/// drop (the drop line; <see cref="ThisWeekViewModel.ResolveDrop"/> decides where a row lands).
/// </summary>
public sealed partial class DayColumn : UserControl
{
    /// <summary>The row being dragged; drags only happen within this window.</summary>
    private static QuickRowViewModel? s_dragged;
    private QuickDropTarget? _target;
    private QuickDayViewModel? _day;

    public DayColumn() => InitializeComponent();

    public QuickDayViewModel? Day
    {
        get => _day;
        set { _day = value; Bindings.Update(); }
    }

    // ---------------------------------------------------------------- x:Bind helpers

    /// <summary>Space before the checkbox/chevron: after the time gutter, plus the child indent (24 px).</summary>
    public static Thickness LeadMargin(bool gutter, bool child, double top) => new((gutter ? 8 : 0) + (child ? 24 : 0), top, 0, 0);
    public static Thickness AddMargin(bool gutter) => new((gutter ? 8 : 0) + 18, 0, 0, 0);
    public static TextDecorations Strike(bool done) => done ? TextDecorations.Strikethrough : TextDecorations.None;
    public static double DoneOpacity(bool done) => done ? 0.55 : 1;
    public static float ChevronAngle(bool expanded) => expanded ? 90 : 0;
    public static string ExpandName(bool expanded, string title) => $"{(expanded ? "Collapse" : "Expand")} {title}";
    public static Visibility ShowProgress(bool complete, bool editing) => complete || editing ? Visibility.Collapsed : Visibility.Visible;

    // ---------------------------------------------------------------- inline edit

    private void OnTitleTapped(object sender, TappedRoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is QuickRowViewModel row) row.Edit();
    }

    private void OnEditLoaded(object sender, RoutedEventArgs e)
    {
        var box = (TextBox)sender;
        box.Focus(FocusState.Programmatic);
        if (box.DataContext is QuickRowViewModel { SelectTimeOnEdit: true }) box.Select(0, Math.Max(0, box.Text.IndexOf(' ')));
        else box.Select(box.Text.Length, 0);
    }

    private void OnEditKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not QuickRowViewModel row) return;
        if (StaysInField(e) || e.Key is not (VirtualKey.Enter or VirtualKey.Escape)) return;
        e.Handled = true;
        FocusRow(Day!.Rows.IndexOf(row)); // before the field goes: WinUI would move focus to some other control
        if (e.Key == VirtualKey.Escape) { row.CancelEdit(); return; }
        row.CommitEdit();
        FocusRow(Day!.Rows.IndexOf(row)); // a new start time can move the row
    }

    /// <summary>A key the field had no use for (End at the end of the text) would go on to the list, which moves to another row.</summary>
    private static bool StaysInField(KeyRoutedEventArgs e) =>
        e.Key is (VirtualKey.Up or VirtualKey.Down or VirtualKey.Home or VirtualKey.End or VirtualKey.PageUp or VirtualKey.PageDown) && (e.Handled = true);

    private void OnEditLostFocus(object sender, RoutedEventArgs e) =>
        (((FrameworkElement)sender).DataContext as QuickRowViewModel)?.CommitEdit();

    // ---------------------------------------------------------------- keys on a row

    /// <summary>Enter or F2 edits, Space checks an item or expands a group, Delete deletes. The arrow keys are the list's own.</summary>
    /// <remarks>The preview event, because the list keeps Enter for itself.</remarks>
    private void OnRowKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.KeyStatus.WasKeyDown || e.OriginalSource is not SelectorItem container || RowsList.ItemFromContainer(container) is not QuickRowViewModel row) return;
        var command = (e.Key, row.Kind) switch
        {
            (VirtualKey.Enter or VirtualKey.Space, QuickRowKind.GroupAdd) => row.StartAddingCommand,
            (_, QuickRowKind.GroupAdd) => null,
            (VirtualKey.Enter or VirtualKey.F2, _) => row.EditCommand,
            (VirtualKey.Space, QuickRowKind.Group) => row.ToggleExpandedCommand,
            (VirtualKey.Space, _) => row.ToggleCheckedCommand,
            (VirtualKey.Delete, _) => row.DeleteCommand,
            _ => null,
        };
        if (command is null) return;
        e.Handled = true;
        var index = Day!.Rows.IndexOf(row);
        command.Execute(null);
        if (e.Key == VirtualKey.Delete) FocusRow(Math.Min(index, Day.Rows.Count - 1));
    }

    private void FocusRow(int index)
    {
        if (index < 0) return;
        RowsList.UpdateLayout();
        (RowsList.ContainerFromIndex(index) as Control)?.Focus(FocusState.Programmatic);
    }

    // ---------------------------------------------------------------- context menu

    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (Menus.ItemAt<QuickRowViewModel>(RowsList, e.OriginalSource) is var (row, container) && row is { Kind: not QuickRowKind.GroupAdd, IsEditing: false })
            Menus.Show(CreateMenu(row), container, e);
    }

    private static MenuFlyout CreateMenu(QuickRowViewModel row)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(Menus.Item("Edit", "\uE70F", () => row.EditCommand.Execute(null)));
        menu.Items.Add(Menus.Item(row.HasTime ? "Change start time" : "Set start time", "\uE823", () => row.SetStartTimeCommand.Execute(null)));
        if (row.HasTime) menu.Items.Add(Menus.Item("Clear start time", null, () => row.ClearStartTimeCommand.Execute(null)));
        if (row.IsGroup) menu.Items.Add(Menus.Item("Ungroup", "\uE8FD", () => row.UngroupCommand.Execute(null)));
        if (row.CanMakeGroup) menu.Items.Add(Menus.Item("Make group", "\uE8FD", () => row.MakeGroupCommand.Execute(null)));
        if (!row.IsGroup) menu.Items.Add(Menus.Item("Move to project…", "\uE8DE", () => App.Window.OpenTask(row.Item.Id)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Menus.Item(row.IsGroup ? "Delete group" : "Delete", "\uE74D", () => row.DeleteCommand.Execute(null)));
        return menu;
    }

    // ---------------------------------------------------------------- add fields

    private void OnAddLoaded(object sender, RoutedEventArgs e) => ((TextBox)sender).Focus(FocusState.Programmatic);

    private void OnAddKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (Day is not { } day) return;
        if (e.Key == VirtualKey.Enter)
        {
            day.Owner.Add(day);
            ((TextBox)sender).ClearUndoRedoHistory(); // so Ctrl+Z takes back the added item, not the emptied field
        }
        else if (e.Key == VirtualKey.Escape)
        {
            day.AddText = "";
            day.IsAdding = false;
            AddButton.Focus(FocusState.Programmatic);
        }
        else return;
        e.Handled = true;
    }

    /// <summary>Leaving the field keeps what was typed.</summary>
    private void OnAddLostFocus(object sender, RoutedEventArgs e)
    {
        if (Day is not { IsAdding: true } day) return;
        day.Owner.Add(day);
        day.IsAdding = false;
    }

    private void OnGroupAddKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not QuickRowViewModel row || StaysInField(e)) return;
        if (e.Key == VirtualKey.Enter)
        {
            row.Owner.Add(row);
            ((TextBox)sender).ClearUndoRedoHistory();
        }
        else if (e.Key == VirtualKey.Escape)
        {
            row.AddText = "";
            row.IsAdding = false;
            FocusRow(Day!.Rows.IndexOf(row));
        }
        else return;
        e.Handled = true;
    }

    private void OnGroupAddLostFocus(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not QuickRowViewModel { IsAdding: true } row) return;
        row.Owner.Add(row);
        row.IsAdding = false;
    }

    // ---------------------------------------------------------------- overdue badge

    private void OnOverdueClick(object sender, RoutedEventArgs e)
    {
        if (Day is not { } day) return;
        day.Owner.HighlightOverdue();
        if (day.Owner.EarlierOverdue.Count > 0) FlyoutBase.ShowAttachedFlyout((FrameworkElement)sender);
    }

    // ---------------------------------------------------------------- drag and drop

    private void OnDragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        if (e.Items[0] is not QuickRowViewModel { Kind: not QuickRowKind.GroupAdd, IsEditing: false } row)
        {
            e.Cancel = true;
            return;
        }
        s_dragged = row;
        e.Data.RequestedOperation = DataPackageOperation.Move;
    }

    private void OnDragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args) => s_dragged = null;

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (s_dragged is null || Day is not { } day) return;
        var target = day.Owner.ResolveDrop(s_dragged, day, GapAt(e.GetPosition(RowsList).Y));
        _target = target;
        ShowDropLine(target);
        e.AcceptedOperation = DataPackageOperation.Move;
        e.DragUIOverride.IsCaptionVisible = false;
        e.DragUIOverride.IsGlyphVisible = false;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        DropLine.Visibility = Visibility.Collapsed;
        if (s_dragged is { } row && Day is { } day && _target is { } target) day.Owner.Drop(row, day, target);
        _target = null;
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        DropLine.Visibility = Visibility.Collapsed;
        _target = null;
    }

    /// <summary>The gap nearest to <paramref name="y"/>: before the first row whose middle is below it.</summary>
    private int GapAt(double y)
    {
        var count = Day!.Rows.Count;
        for (var i = 0; i < count; i++)
            if (RowsList.ContainerFromIndex(i) is FrameworkElement row && y < Top(row) + row.ActualHeight / 2) return i;
        return count;
    }

    private double Top(FrameworkElement row) => row.TransformToVisual(RowsList).TransformPoint(default).Y;

    private void ShowDropLine(QuickDropTarget target)
    {
        var rows = Day!.Rows;
        double y = 0;
        if (target.Gap < rows.Count && RowsList.ContainerFromIndex(target.Gap) is FrameworkElement below) y = Top(below);
        else if (rows.Count > 0 && RowsList.ContainerFromIndex(rows.Count - 1) is FrameworkElement last) y = Top(last) + last.ActualHeight;
        // Rows have 8 px padding; inside a group the line starts at the children's checkboxes.
        var x = 8 + (target.Group is null ? 0 : (rows[0].ShowGutter ? 52 : 0) + 24);
        Canvas.SetLeft(DropLine, x);
        Canvas.SetTop(DropLine, y - 1);
        DropLine.Width = Math.Max(0, RowsList.ActualWidth - x - 8);
        DropLine.Visibility = Visibility.Visible;
    }
}

/// <summary>Item, group or group-add template for a day row.</summary>
public sealed partial class QuickRowTemplateSelector : DataTemplateSelector
{
    public DataTemplate? Item { get; set; }
    public DataTemplate? Group { get; set; }
    public DataTemplate? Add { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => ((QuickRowViewModel)item).Kind switch
    {
        QuickRowKind.Group => Group,
        QuickRowKind.GroupAdd => Add,
        _ => Item,
    };

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
