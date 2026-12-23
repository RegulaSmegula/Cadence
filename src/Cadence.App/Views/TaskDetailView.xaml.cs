using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Cadence.ViewModels;
using Windows.System;

namespace Cadence.Views;

/// <summary>The task detail overlay. View concerns only: focus, keys and the tag suggestions.</summary>
public sealed partial class TaskDetailView : UserControl
{
    internal TaskDetailView(TaskDetailViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Rendered.CheckToggled += viewModel.ToggleDescriptionCheck;
    }

    public TaskDetailViewModel ViewModel { get; }

    private void OnTitleLostFocus(object sender, RoutedEventArgs e) => ViewModel.EndTitleEdit();

    private void OnNewEpic(object sender, RoutedEventArgs e)
    {
        if (ViewModel.ProjectId is { } project) App.Window.EditEpic(project, null, ViewModel.SetEpic);
    }

    private void OnDelete(object sender, RoutedEventArgs e) => TaskMenu.Delete([ViewModel.Id]);

    // ---------------------------------------------------------------- timer and time log

    /// <summary>Accent while running.</summary>
    public static Style TimerStyle(bool running) => (Style)Application.Current.Resources[running ? "AccentButtonStyle" : "DefaultButtonStyle"];

    private void OnAddSession(object sender, RoutedEventArgs e) => SessionEditor.Show(ViewModel.EditSession(null), (Button)sender, end: false);

    private void OnEditSession(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is SessionRow row) SessionEditor.Show(ViewModel.EditSession(row.Id), (Button)sender, end: false);
    }

    private void OnDeleteSession(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not SessionRow row) return;
        ViewModel.DeleteSession(row.Id);
        App.Window.ViewModel.ShowDeleted($"the session of {row.Day}, {row.Times}");
    }

    /// <summary>Opens a session (empty: the latest) with its end selected, once the panel is there (after an auto-stop, or "No" to the reminder).</summary>
    internal async void EditSession(Guid id)
    {
        await Task.Delay(400); // the panel slides in, and takes focus
        var session = ViewModel.Sessions.FirstOrDefault(s => s.Id == id) ?? ViewModel.Sessions.FirstOrDefault();
        if (session is null || SessionList.ContainerFromItem(session) is not FrameworkElement row || !row.IsLoaded) return;
        row.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0.3 });
        await Task.Delay(50); // the flyout goes where the row is after scrolling
        if (row.IsLoaded) SessionEditor.Show(ViewModel.EditSession(session.Id), row, end: true);
    }

    // ---------------------------------------------------------------- description

    private void OnDescriptionButton(object sender, RoutedEventArgs e) => EditDescription(!ViewModel.IsEditingDescription);

    private void OnDescriptionDoubleTapped(object sender, DoubleTappedRoutedEventArgs e) => EditDescription(true);

    private void OnDescriptionKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape) return;
        EditDescription(false);
        e.Handled = true; // the overlay stays open
    }

    private void EditDescription(bool edit)
    {
        ViewModel.IsEditingDescription = edit;
        if (!edit) { DescriptionButton.Focus(FocusState.Programmatic); return; }
        DescriptionBox.UpdateLayout(); // it was collapsed
        DescriptionBox.Focus(FocusState.Programmatic);
        DescriptionBox.Select(DescriptionBox.Text.Length, 0);
    }

    // ---------------------------------------------------------------- tags

    private void OnTagFocus(object sender, RoutedEventArgs e)
    {
        TagBox.ItemsSource = ViewModel.SuggestTags(TagBox.Text);
        TagBox.IsSuggestionListOpen = true;
    }

    private void OnTagTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput) sender.ItemsSource = ViewModel.SuggestTags(sender.Text);
    }

    private void OnTagSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        ViewModel.AddTag(args.ChosenSuggestion as string ?? args.QueryText);
        sender.Text = "";
        sender.ItemsSource = ViewModel.SuggestTags("");
    }

    private void OnRemoveTag(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is string tag) ViewModel.RemoveTag(tag);
    }

    // ---------------------------------------------------------------- checklist and links

    private void OnNewStepKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        ViewModel.AddStep();
        ((TextBox)sender).ClearUndoRedoHistory(); // so Ctrl+Z takes back the added item, not the emptied field
        e.Handled = true;
    }

    /// <summary>Leaving the field keeps what was typed.</summary>
    private void OnNewStepLostFocus(object sender, RoutedEventArgs e) => ViewModel.AddStep();

    private void OnStepKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        NewStepBox.Focus(FocusState.Programmatic);
        e.Handled = true;
    }

    /// <summary>A step that was emptied goes away.</summary>
    private void OnStepLostFocus(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ChecklistEntryViewModel step && string.IsNullOrWhiteSpace(step.Text)) step.Remove();
    }

    private void OnLinkKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        if (ViewModel.AddLinkCommand.CanExecute(null)) ViewModel.AddLinkCommand.Execute(null);
        e.Handled = true;
    }
}
