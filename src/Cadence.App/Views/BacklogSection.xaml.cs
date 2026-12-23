using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Cadence.Core.Model;
using Cadence.ViewModels;
using Windows.System;

namespace Cadence.Views;

/// <summary>The backlog on the project page: tasks in no sprint, grouped by epic. The actions for selected tasks are in <see cref="ProjectView"/>.</summary>
public sealed partial class BacklogSection : UserControl
{
    internal BacklogSection(ProjectViewModel viewModel)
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
}

/// <summary>Epic header or task row.</summary>
public sealed partial class BacklogTemplateSelector : DataTemplateSelector
{
    public DataTemplate? Header { get; set; }
    public DataTemplate? Task { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => ((TaskRowViewModel)item).IsHeader ? Header : Task;
    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
