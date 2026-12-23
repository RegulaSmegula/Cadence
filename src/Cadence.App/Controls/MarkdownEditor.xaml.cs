using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Cadence.Core.Model;
using Cadence.Services;
using Cadence.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;
using Windows.System;

namespace Cadence.Controls;

/// <summary>
/// Markdown to read and to edit: the descriptions of tasks, epics and projects, and documents. Images can be pasted,
/// dropped, or picked with a button; they go to the data folder's assets.
/// </summary>
public sealed partial class MarkdownEditor : UserControl
{
    private MarkdownEditViewModel? _viewModel;

    public MarkdownEditor()
    {
        InitializeComponent();
        View.CheckToggled += line => ViewModel?.ToggleCheck(line);
    }

    /// <summary>Set once, before it's shown.</summary>
    public MarkdownEditViewModel? ViewModel
    {
        get => _viewModel;
        set { _viewModel = value; Bindings.Update(); }
    }

    /// <summary>Above the text, and its name for Narrator. Empty for a document, where the text is all there is.</summary>
    public string Title { get; set; } = "Description";
    public string BoxName => Title.Length > 0 ? Title : "Text";

    /// <summary>On the project page: no title, the buttons beside the text, lines that aren't too long, and without text only the hint.</summary>
    public bool IsCompact
    {
        get;
        set
        {
            field = value;
            if (!value) return;
            Title = "";
            Layout.RowSpacing = 0;
            Bar.Margin = new Thickness(12, 0, 0, 0);
            Bar.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetRow(Bar, 1);
            Grid.SetColumn(Bar, 1);
            Grid.SetColumnSpan(Bar, 1);
            Reader.MaxWidth = 960;
            Reader.HorizontalAlignment = HorizontalAlignment.Left;
            HintButton.Margin = new Thickness(-8, 0, 0, 0);
            Bindings.Update(); // the title
        }
    }

    private Visibility ShowBar(bool showHint) => Ui.HideIf(IsCompact && showHint);

    /// <summary>Shown when there is no text; a click starts editing.</summary>
    public string Hint { get; set; } = "Add a description…";

    private void OnModeButton(object sender, RoutedEventArgs e) => Edit(ViewModel is { IsEditing: false });

    private void OnDoubleTapped(object sender, DoubleTappedRoutedEventArgs e) => Edit(true);

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape) return;
        Edit(false);
        e.Handled = true; // the overlay stays open
    }

    /// <summary>Starts editing with the cursor at the end, or shows the result.</summary>
    internal void Edit(bool edit)
    {
        if (ViewModel is null) return;
        ViewModel.IsEditing = edit;
        if (!edit) { (IsCompact && ViewModel.ShowHint ? HintButton : ModeButton).Focus(FocusState.Programmatic); return; }
        Box.UpdateLayout(); // it was collapsed
        Box.Focus(FocusState.Programmatic);
        Box.Select(Box.Text.Length, 0);
    }

    // ---------------------------------------------------------------- images

    private async void OnAddImage(object sender, RoutedEventArgs e)
    {
        if (await ImageImport.PickInlineAsync() is not { } image) return;
        Insert([image]);
        if (ViewModel is { IsEditing: true }) Box.Focus(FocusState.Programmatic);
    }

    /// <summary>An image, or copied image files. Text goes first: Office and others put a picture of it next to it.</summary>
    private async void OnPaste(object sender, TextControlPasteEventArgs e)
    {
        DataPackageView content;
        try { content = Clipboard.GetContent(); }
        catch (System.Runtime.InteropServices.COMException) { return; } // another program has it open
        if (content.Contains(StandardDataFormats.Text) || !HasImage(content)) return;
        e.Handled = true;
        Insert(await ReadAsync(content));
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (!HasImage(e.DataView)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "Add image";
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (!HasImage(e.DataView)) return;
        e.Handled = true;
        var deferral = e.GetDeferral();
        try { Insert(await ReadAsync(e.DataView)); }
        finally { deferral.Complete(); }
    }

    private static bool HasImage(DataPackageView data) => data.Contains(StandardDataFormats.StorageItems) || data.Contains(StandardDataFormats.Bitmap);

    /// <summary>The images in it as Markdown; what isn't an image gives a notice.</summary>
    private static async Task<List<string>> ReadAsync(DataPackageView data)
    {
        var images = new List<string>();
        if (data.Contains(StandardDataFormats.StorageItems))
        {
            foreach (var item in await data.GetStorageItemsAsync())
                if (await ImageImport.ImportInlineAsync(item.Path) is { } image) images.Add(image);
        }
        else
        {
            var bitmap = await data.GetBitmapAsync();
            using IRandomAccessStream stream = await bitmap.OpenReadAsync();
            if (await ImageImport.ImportInlineAsync(stream) is { } image) images.Add(image);
        }
        return images;
    }

    /// <summary>At the cursor while editing, else at the end.</summary>
    private void Insert(List<string> images)
    {
        if (images.Count == 0 || ViewModel is null) return;
        var text = string.Join("\r", images);
        if (!ViewModel.IsEditing) { ViewModel.Append(text); return; }
        text += "\r"; // typing goes on below it
        var end = Box.SelectionStart + text.Length;
        Box.SelectedText = text;
        Box.Select(end, 0);
    }
}
