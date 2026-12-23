using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Cadence.ViewModels;
using Windows.System;

namespace Cadence.Views;

/// <summary>The flyout of a planner day's "+". A click adds a task and leaves the flyout open.</summary>
public sealed partial class TaskPicker : UserControl
{
    private readonly Flyout _flyout;

    private TaskPicker(TaskPickerViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        _flyout = new Flyout { Content = this };
        _flyout.Closed += (_, _) => viewModel.Dispose();
    }

    public TaskPickerViewModel ViewModel { get; }

    internal static void Show(TaskPickerViewModel viewModel, FrameworkElement at) => new TaskPicker(viewModel)._flyout.ShowAt(at);

    /// <summary>Headers don't react to the pointer or the keyboard. Containers are recycled, so tasks set it back.</summary>
    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue) return;
        var isTask = args.Item is PickerRowViewModel { Kind: PickerRowKind.Task };
        args.ItemContainer.IsHitTestVisible = isTask;
        args.ItemContainer.IsTabStop = isTask;
    }

    private void OnRowClick(object sender, ItemClickEventArgs e) => ViewModel.Toggle((PickerRowViewModel)e.ClickedItem);

    /// <summary>Enter makes a new task of what was typed, unless there is one with that title; Down goes to the tasks found, where Enter plans one.</summary>
    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Down)
        {
            if (ViewModel.Rows.FirstOrDefault(r => r.Kind == PickerRowKind.Task) is not { } first) return;
            (RowsList.ContainerFromItem(first) as Control)?.Focus(FocusState.Keyboard);
        }
        else if (e.Key == VirtualKey.Enter)
        {
            if (e.KeyStatus.WasKeyDown || string.IsNullOrWhiteSpace(ViewModel.Search)) return;
            if (ViewModel.PlanTyped()) ((TextBox)sender).SelectAll(); // ready for the next one
            else NewTask();
        }
        else return;
        e.Handled = true;
    }

    private void OnNewTask(object sender, RoutedEventArgs e) => NewTask();

    private void NewTask()
    {
        _flyout.Hide();
        App.Window.NewTask(ViewModel.Day, ViewModel.Search.Trim());
    }
}

/// <summary>Project header, epic header or task row.</summary>
public sealed partial class PickerTemplateSelector : DataTemplateSelector
{
    public DataTemplate? Project { get; set; }
    public DataTemplate? Epic { get; set; }
    public DataTemplate? Task { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => ((PickerRowViewModel)item).Kind switch
    {
        PickerRowKind.Project => Project,
        PickerRowKind.Epic => Epic,
        _ => Task,
    };

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
