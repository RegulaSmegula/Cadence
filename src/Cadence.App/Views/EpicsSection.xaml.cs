using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Cadence.Core.Model;
using Cadence.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;

namespace Cadence.Views;

/// <summary>The epics on the project page: an Expander each, with the description and all tasks in it.</summary>
public sealed partial class EpicsSection : UserControl
{
    /// <summary>The epic being dragged; drags only happen within this window.</summary>
    private ProjectEpicViewModel? _dragged;

    internal EpicsSection(ProjectViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        AddHandler(PointerMovedEvent, new PointerEventHandler(OnPointerMoved), handledEventsToo: true);
    }

    public ProjectViewModel ViewModel { get; }

    /// <summary>Expands an epic; returns its element once there is one.</summary>
    internal FrameworkElement? Expand(Guid id)
    {
        if (ViewModel.Epics.FirstOrDefault(v => v.Id == id) is not { } epic) return null;
        epic.Expand(true);
        Epics.UpdateLayout();
        return Epics.ContainerFromItem(epic) as FrameworkElement;
    }

    /// <summary>The due date stands out more the closer it is; styles, so the colours follow the theme.</summary>
    public static Style DueStyle(DueState state) => (Style)Application.Current.Resources[state switch
    {
        DueState.Overdue => "OverdueTextStyle",
        DueState.Soon => "DueSoonTextStyle",
        DueState.Normal => "BodyStrongTextBlockStyle",
        _ => "HintTextStyle",
    }];

    private static ProjectEpicViewModel? EpicOf(object sender) => ((FrameworkElement)sender).Tag as ProjectEpicViewModel;

    private void OnOpenClick(object sender, RoutedEventArgs e)
    {
        if (EpicOf(sender) is { } epic) App.Window.OpenEpicDetail(epic.Id);
    }

    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        if (EpicOf(sender) is { } epic) Menu(epic).ShowAt((FrameworkElement)sender);
    }

    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (EpicOf(sender) is { } epic) Menus.Show(Menu(epic), sender, e);
    }

    private MenuFlyout Menu(ProjectEpicViewModel epic)
    {
        var at = ViewModel.Epics.IndexOf(epic);
        return new()
        {
            Items =
            {
                Menus.Item("Open", "\uE8A7", () => App.Window.OpenEpicDetail(epic.Id)),
                Menus.Item("Edit", "\uE70F", () => App.Window.EditEpic(ViewModel.Id, epic.Id)),
                Menus.Item("Move up", "\uE74A", () => ViewModel.MoveEpic(epic.Id, ViewModel.Epics[at - 1].Id), at > 0),
                Menus.Item("Move down", "\uE74B", () => ViewModel.MoveEpic(epic.Id, at + 2 < ViewModel.Epics.Count ? ViewModel.Epics[at + 2].Id : null), at < ViewModel.Epics.Count - 1),
                new MenuFlyoutSeparator(),
                Menus.Item("Delete", "\uE74D", () => Delete(epic.Id)),
            },
        };
    }

    // ---------------------------------------------------------------- drag to reorder

    /// <summary>The header that was pressed, and where. It's in a button, which keeps the pointer: CanDrag has no effect on it.</summary>
    private (UIElement Header, Point At)? _pressed;

    private void OnHeaderPressed(object sender, PointerRoutedEventArgs e) => _pressed = ((UIElement)sender, e.GetCurrentPoint(this).Position);

    private async void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) _pressed = null;
        if (_pressed is not var (header, from) || Math.Max(Math.Abs(point.Position.X - from.X), Math.Abs(point.Position.Y - from.Y)) < 8) return;
        _pressed = null;
        await header.StartDragAsync(e.GetCurrentPoint(header));
    }

    private void OnDragStarting(UIElement sender, DragStartingEventArgs e)
    {
        _dragged = EpicOf(sender);
        e.Data.RequestedOperation = DataPackageOperation.Move;
    }

    private void OnDropCompleted(UIElement sender, DropCompletedEventArgs args) => _dragged = null;

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (_dragged is null) return;
        var line = Line(sender);
        line.VerticalAlignment = IsBelow(sender, e) ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        line.Visibility = Visibility.Visible;
        e.AcceptedOperation = DataPackageOperation.Move;
        e.DragUIOverride.IsCaptionVisible = false;
        e.DragUIOverride.IsGlyphVisible = false;
    }

    private void OnDragLeave(object sender, DragEventArgs e) => Line(sender).Visibility = Visibility.Collapsed;

    private void OnDrop(object sender, DragEventArgs e)
    {
        Line(sender).Visibility = Visibility.Collapsed;
        if (_dragged is not { } epic || EpicOf(sender) is not { } target) return;
        var next = ViewModel.Epics.IndexOf(target) + 1;
        ViewModel.MoveEpic(epic.Id, !IsBelow(sender, e) ? target.Id : next < ViewModel.Epics.Count ? ViewModel.Epics[next].Id : null);
    }

    private static bool IsBelow(object epic, DragEventArgs e) => e.GetPosition((UIElement)epic).Y > ((FrameworkElement)epic).ActualHeight / 2;

    private static Rectangle Line(object epic) => (Rectangle)((Panel)epic).Children[^1];

    private static void Delete(Guid id)
    {
        if (App.Data.Data.Epics.Find(e => e.Id == id) is not { } epic) return;
        ProjectList.Delete(App.Data.Data, epic, DateTimeOffset.UtcNow); // its tasks stay in the project, without an epic
        App.Data.MarkChanged();
        App.Window.ViewModel.ShowDeleted($"“{epic.Name}”");
    }
}
