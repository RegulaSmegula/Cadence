using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Cadence.Core.Model;
using Cadence.ViewModels;
using Windows.System;

namespace Cadence.Views;

/// <summary>A list of documents with a "New document" button: in a project, and in the detail of a task or epic.</summary>
public sealed partial class DocumentsView : UserControl
{
    private DocumentsViewModel? _viewModel;

    public DocumentsView() => InitializeComponent();

    /// <summary>Set once, before it's shown.</summary>
    public DocumentsViewModel? ViewModel
    {
        get => _viewModel;
        set { _viewModel = value; Bindings.Update(); }
    }

    /// <summary>False on the project page, where the section's header has the title and the button.</summary>
    public bool ShowsTitle { get; set; } = true;

    /// <summary>Shown when there are none.</summary>
    public string Hint { get; set; } = "No documents yet.";

    private void OnClick(object sender, ItemClickEventArgs e) => App.Window.OpenDocument(((DocumentRow)e.ClickedItem).Id);

    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (Menus.ItemAt<DocumentRow>(List, e.OriginalSource) is not var (row, container)) return;
        Menus.Show(new MenuFlyout
        {
            Items =
            {
                Menus.Item("Open", "\uE8A7", () => App.Window.OpenDocument(row.Id)),
                new MenuFlyoutSeparator(),
                Menus.Item("Delete", "\uE74D", () => Delete(row.Id)),
            },
        }, container, e);
    }

    private void OnListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Delete || Menus.ItemAt<DocumentRow>(List, e.OriginalSource) is not var (row, _)) return;
        e.Handled = true;
        Delete(row.Id);
    }

    internal static void Delete(Guid id)
    {
        if (App.Data.Data.Documents.Find(d => d.Id == id) is not { } document) return;
        App.Data.Data.Documents.Remove(document);
        App.Data.MarkChanged();
        App.Window.ViewModel.ShowDeleted($"“{DocumentList.TitleOf(document)}”");
    }
}
