using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Cadence.Core.Model;
using Cadence.ViewModels;
using Windows.System;

namespace Cadence.Views;

/// <summary>The Backlog tab of a project: tasks in no sprint, grouped by epic.</summary>
public sealed partial class BacklogTab : UserControl
{
    internal BacklogTab(ProjectViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        viewModel.AddRequested += () => AddBox.Focus(FocusState.Programmatic);
    }

    public ProjectViewModel ViewModel { get; }

    /// <summary>"No epic" has a hollow dot.</summary>
    public static double HollowStroke(Guid? epic) => epic is null ? 1 : 0;

    public static Style PriorityStyle(Priority priority) =>
        (Style)Application.Current.Resources[priority == Priority.Urgent ? "UrgentIconStyle" : "SecondaryIconStyle"];

    private void SetShowDone(bool? value) => ViewModel.ShowDone = value == true;

    private void OnAddKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        ViewModel.AddTask();
        ((TextBox)sender).ClearUndoRedoHistory(); // so Ctrl+Z takes back the added item, not the emptied field
        e.Handled = true;
    }

    private void OnRowClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is BacklogRowViewModel { IsHeader: false } row) App.Window.OpenTask(row.Id!.Value);
    }

    /// <summary>On a selected row the menu is for the whole selection, otherwise for that row.</summary>
    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (Menus.ItemAt<BacklogRowViewModel>(Rows, e.OriginalSource) is not var (row, container) || row.IsHeader) return;
        Menus.Show(TaskMenu.Create(row.IsSelected ? ViewModel.SelectedIds : [row.Id!.Value]), container, e);
    }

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

/// <summary>Epic header or task row.</summary>
public sealed partial class BacklogTemplateSelector : DataTemplateSelector
{
    public DataTemplate? Header { get; set; }
    public DataTemplate? Task { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => ((BacklogRowViewModel)item).IsHeader ? Header : Task;
    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
