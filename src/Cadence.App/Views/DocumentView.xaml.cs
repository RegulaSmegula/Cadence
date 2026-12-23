using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Cadence.ViewModels;
using Windows.System;

namespace Cadence.Views;

/// <summary>The document overlay. View concerns only: focus, keys and the link suggestions.</summary>
public sealed partial class DocumentView : UserControl
{
    internal DocumentView(DocumentViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public DocumentViewModel ViewModel { get; }

    /// <summary>Enter goes on to the text.</summary>
    private void OnTitleKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        Editor.Edit(true);
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsNew) App.Window.Close(this); // nothing was saved yet
        else DocumentsView.Delete(ViewModel.Id);
    }

    // ---------------------------------------------------------------- link

    private void OnLinkFocus(object sender, RoutedEventArgs e)
    {
        LinkBox.ItemsSource = ViewModel.SuggestLinks(LinkBox.Text);
        LinkBox.IsSuggestionListOpen = true;
    }

    private void OnLinkTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput) sender.ItemsSource = ViewModel.SuggestLinks(sender.Text);
    }

    /// <summary>A click or Enter on a suggestion; Enter in the box takes the first one that fits what was typed.</summary>
    private void OnLinkSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var choice = args.ChosenSuggestion as Choice ?? (args.QueryText.Trim().Length > 0 ? ViewModel.SuggestLinks(args.QueryText).FirstOrDefault() : null);
        if (choice?.Id is not { } id) return;
        sender.Text = "";
        ViewModel.LinkTo(id);
        LinkButton.UpdateLayout(); // it was collapsed
        LinkButton.Focus(FocusState.Programmatic);
    }

    private void OnOpenLink(object sender, RoutedEventArgs e) => ViewModel.OpenLink();

    private void OnUnlink(object sender, RoutedEventArgs e)
    {
        ViewModel.Unlink();
        Editor.Focus(FocusState.Programmatic);
    }
}
