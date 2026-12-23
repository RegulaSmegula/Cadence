using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Cadence.Controls;
using Cadence.ViewModels;

namespace Cadence.Views;

/// <summary>The project overlay: banner with totals, and one page with a collapsible section per subject.</summary>
public sealed partial class ProjectView : UserControl
{
    /// <summary>In the order of the page, with what makes the content: when it's first needed.</summary>
    private readonly (Expander Section, string Name, Func<UIElement> Create)[] _sections;
    private readonly BoardSection _board;
    private EpicsSection? _epics;
    private MarkdownEditor? _description;
    /// <summary>A link is opening a section: that isn't a choice of the user to remember.</summary>
    private bool _opening;

    internal ProjectView(ProjectViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        TextShadow.Attach(Title, TitleShadow);
        _board = new BoardSection(viewModel.Sprints);
        _sections =
        [
            (DescriptionSection, "Description", () => _description = new MarkdownEditor { IsCompact = true, ViewModel = viewModel.Description }),
            (TimeSection, "Time", () => new TimeSection(viewModel.TimeSpent)),
            (DocumentsSection, "Documents", () => new DocumentsView
            {
                ShowsTitle = false,
                Hint = "No documents yet. Keep notes about the project here, and link them to an epic or a task.",
                ViewModel = viewModel.Documents, // last: it fills in the texts
            }),
            (BoardSection, "Board", () => _board),
            (BacklogSection, "Backlog", () => new BacklogSection(viewModel)),
            (EpicsSection, "Epics", () => _epics = new EpicsSection(viewModel)),
            (SprintsSection, "Sprints", () => new SprintsSection(this)),
        ];
        foreach (var (section, name, _) in _sections)
        {
            section.IsExpanded = !viewModel.IsCollapsed(name);
            section.Expanding += (_, _) => { Fill(section); Remember(section, name); };
            section.Collapsed += (_, _) => Remember(section, name);
        }
        for (var i = 0; i < 3; i++) if (_sections[i].Section.IsExpanded) Fill(_sections[i].Section);
        CompositionTarget.Rendering += OnFirstFrame;

        SizeChanged += (_, e) => Arrange(e.NewSize.Width);
        Scroller.SizeChanged += (_, e) => _board.FitTo(e.NewSize.Height);
        Scroller.AddHandler(PointerPressedEvent, new PointerEventHandler((_, e) => DashboardView.LeaveField(this, Scroller, e)), handledEventsToo: true);
        viewModel.Description.PropertyChanged += (_, e) =>
        {
            // Done without a text: the section makes way for the invitation.
            if (e.PropertyName == nameof(MarkdownEditViewModel.IsEditing) && viewModel.Description.ShowHint)
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => DescriptionInvite.Focus(FocusState.Programmatic));
        };
    }

    public ProjectViewModel ViewModel { get; }

    /// <summary>Where the card's picture flies to.</summary>
    internal UIElement PictureElement => Picture;

    // ---------------------------------------------------------------- sections

    /// <summary>What is below the fold is made after the first frame, a section at a time.</summary>
    private void OnFirstFrame(object? sender, object e)
    {
        CompositionTarget.Rendering -= OnFirstFrame;
        FillNext();

        void FillNext() => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (Array.Find(_sections, s => s.Section is { IsExpanded: true, Content: null }).Section is not { } section) return;
            Fill(section);
            FillNext();
        });
    }

    private void Fill(Expander section) => section.Content ??= Array.Find(_sections, s => s.Section == section).Create();

    /// <summary>Beside each other the two are equally high, unless one is collapsed.</summary>
    public static VerticalAlignment SideBySide(bool isExpanded) => isExpanded ? VerticalAlignment.Stretch : VerticalAlignment.Top;

    private void Remember(Expander section, string name)
    {
        if (!_opening) ViewModel.Remember(name, isCollapsed: !section.IsExpanded);
    }

    private void Arrange(double width)
    {
        var wide = width >= 1240;
        DocumentsColumn.Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        TimeAndDocuments.ColumnSpacing = wide ? 8 : 0;
        TimeAndDocuments.RowSpacing = wide ? 0 : 8;
        Grid.SetColumn(DocumentsSection, wide ? 1 : 0);
        Grid.SetRow(DocumentsSection, wide ? 0 : 1);
    }

    /// <summary>Opens a section and scrolls to it, or to the <paramref name="item"/> in it, which gets the focus.</summary>
    private async void GoTo(Expander section, Func<FrameworkElement?>? item = null)
    {
        var isOpen = IsLoaded;
        _opening = true;
        section.IsExpanded = true;
        _opening = false;
        foreach (var (other, _, _) in _sections) if (other.IsExpanded) Fill(other); // or it would move once those above it are filled
        if (!isOpen)
        {
            var loaded = new TaskCompletionSource();
            Loaded += (_, _) => loaded.TrySetResult();
            await loaded.Task;
        }
        // After the overlay has put focus on its first control, and once there is something to scroll to: an Expander shows its
        // content a frame later.
        for (var i = 0; i < 20 && (i == 0 || ((FrameworkElement)section.Content).ActualHeight == 0); i++) await Task.Delay(16);
        UpdateLayout();
        var target = item?.Invoke() ?? section;
        if (item is not null) await Task.Delay(50); // the item is an Expander too
        UpdateLayout();
        (FocusManager.FindFirstFocusableElement(target) as Control)?.Focus(item is null ? FocusState.Programmatic : FocusState.Keyboard);
        Scroller.ChangeView(null, target.TransformToVisual(Page).TransformPoint(default).Y + Page.Margin.Top - 8, null, disableAnimation: !isOpen);
    }

    /// <summary>An epic from the search box or the planner.</summary>
    internal void ShowEpic(Guid epic) => GoTo(EpicsSection, () => _epics?.Expand(epic));

    /// <summary>A sprint from the planner or the Sprints section: the board with its tasks.</summary>
    internal void ShowBoard(Guid sprint)
    {
        ViewModel.Sprints.Show(sprint);
        GoTo(BoardSection);
    }

    private void OnAddDescription(object sender, RoutedEventArgs e)
    {
        ViewModel.Description.IsEditing = true; // shows the section
        DescriptionSection.IsExpanded = true;
        Fill(DescriptionSection);
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => _description?.Edit(true));
    }

    private void OnNewDocument(object sender, RoutedEventArgs e) => App.Window.NewDocument(ViewModel.Id);

    private void OnNewEpic(object sender, RoutedEventArgs e) => App.Window.EditEpic(ViewModel.Id, null);

    private void OnNewSprint(object sender, RoutedEventArgs e) => App.Window.EditSprint(ViewModel.Id, null);

    private void OnMoreClick(object sender, RoutedEventArgs e) => ProjectMenu.Create(ViewModel.Id).ShowAt(MoreButton);

    // ---------------------------------------------------------------- the tasks selected in the backlog

    private void OnSprintMenuOpening(object? sender, object e) => Fill(sender, TaskMenu.Sprints(ViewModel.SelectedIds));
    private void OnEpicMenuOpening(object? sender, object e) => Fill(sender, TaskMenu.Epics(ViewModel.SelectedIds));
    private void OnStatusMenuOpening(object? sender, object e) => Fill(sender, TaskMenu.Status(ViewModel.SelectedIds));

    private static void Fill(object? sender, IEnumerable<(string, bool, Action)> choices)
    {
        var items = ((MenuFlyout)sender!).Items;
        items.Clear();
        Menus.Fill(items, choices);
    }

    private void OnDeleteSelected(object sender, RoutedEventArgs e) => TaskMenu.Delete(ViewModel.SelectedIds);
}
