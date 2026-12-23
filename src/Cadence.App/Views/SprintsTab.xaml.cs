using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Cadence.ViewModels;

namespace Cadence.Views;

/// <summary>The Sprints tab of a project. A click opens the sprint on the board.</summary>
public sealed partial class SprintsTab : UserControl
{
    private readonly ProjectView _owner;

    internal SprintsTab(ProjectView owner)
    {
        _owner = owner;
        InitializeComponent();
    }

    public SprintsViewModel ViewModel => _owner.ViewModel.Sprints;

    public static Style StateStyle(bool active) =>
        (Style)Application.Current.Resources[active ? "CaptionStrongTextBlockStyle" : "SecondaryCaptionTextBlockStyle"];

    private void OnNewSprint(object sender, RoutedEventArgs e) => App.Window.EditSprint(ViewModel.ProjectId, null);

    private void OnSprintClick(object sender, ItemClickEventArgs e) => _owner.ShowBoard(((SprintViewModel)e.ClickedItem).Id);

    private void OnStart(object sender, RoutedEventArgs e)
    {
        if (Sprint(sender) is not { } sprint) return;
        SprintMenu.Start(sprint.Id);
        _owner.ShowBoard(sprint.Id);
    }

    private void OnComplete(object sender, RoutedEventArgs e)
    {
        if (Sprint(sender) is { } sprint) App.Window.CompleteSprint(sprint.Id);
    }

    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        if (Sprint(sender) is { } sprint) Menu(sprint).ShowAt((FrameworkElement)sender);
    }

    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (Menus.ItemAt<SprintViewModel>(Rows, e.OriginalSource) is var (sprint, container)) Menus.Show(Menu(sprint), container, e);
    }

    private MenuFlyout Menu(SprintViewModel sprint) => SprintMenu.Create(sprint.Id, () => _owner.ShowBoard(sprint.Id));

    private static SprintViewModel? Sprint(object sender) => ((FrameworkElement)sender).DataContext as SprintViewModel;
}
