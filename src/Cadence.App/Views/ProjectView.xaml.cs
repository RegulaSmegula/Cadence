using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Cadence.Controls;
using Cadence.ViewModels;

namespace Cadence.Views;

/// <summary>The project overlay: banner with totals, and a tab per SelectorBar item.</summary>
public sealed partial class ProjectView : UserControl
{
    private EpicsTab? _epics;
    private BacklogTab? _backlog;
    private SprintsTab? _sprints;
    private BoardTab? _board;
    private DocumentsView? _documents;
    private OverviewTab? _overview;

    internal ProjectView(ProjectViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        TextShadow.Attach(Title, TitleShadow);
        Tabs.SelectedItem = viewModel.Sprints.HasBoard ? BoardItem : BacklogItem;
    }

    public ProjectViewModel ViewModel { get; }

    /// <summary>Where the card's picture flies to.</summary>
    internal UIElement PictureElement => Picture;

    /// <summary>A click on an epic: the backlog, filtered to it.</summary>
    internal void ShowBacklogOf(Guid epic)
    {
        ViewModel.FilterTo(epic);
        Tabs.SelectedItem = BacklogItem;
    }

    /// <summary>An epic opened from the planner: its card on the Epics tab.</summary>
    internal void ShowEpic(Guid epic)
    {
        Tabs.SelectedItem = EpicsItem;
        _epics?.FocusOn(epic);
    }

    /// <summary>A click on a sprint: the board with its tasks.</summary>
    internal void ShowBoard(Guid sprint)
    {
        ViewModel.Sprints.Show(sprint);
        Tabs.SelectedItem = BoardItem;
        BoardItem.Focus(FocusState.Programmatic); // the button or card that was clicked is gone
    }

    private void OnTabChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        var item = sender.SelectedItem;
        TabHost.Content =
            item == BacklogItem ? _backlog ??= new BacklogTab(ViewModel) :
            item == EpicsItem ? _epics ??= new EpicsTab(this) :
            item == BoardItem ? _board ??= new BoardTab(ViewModel.Sprints) :
            item == SprintsItem ? _sprints ??= new SprintsTab(this) :
            item == DocumentsItem ? _documents ??= new DocumentsView
            {
                ViewModel = ViewModel.Documents,
                Margin = new Thickness(24, 16, 24, 16),
                Hint = "No documents yet. Keep notes about the project here, and link them to an epic or a task.",
            } :
            _overview ??= new OverviewTab(ViewModel);
    }

    private void OnMoreClick(object sender, RoutedEventArgs e) => ProjectMenu.Create(ViewModel.Id).ShowAt(MoreButton);
}
