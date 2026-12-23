using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Cadence.Core.Storage;

namespace Cadence.Views;

/// <summary>The ContentDialogs: first run, load problems and confirmations.</summary>
public static class DataDialogs
{
    /// <summary>First run: returns the chosen data folder. Keeps asking until one is chosen.</summary>
    public static async Task<string> ChooseDataFolderAsync(XamlRoot root, WindowId window, string defaultFolder)
    {
        while (true)
        {
            var dialog = Create(root, "Where should your data live?", Text(
                "Your projects, tasks and links are kept in one folder. To use them on more than one PC, choose a folder that syncs, such as one in Google Drive that's available offline.",
                "If the folder already has data from your other PC, it's loaded, not overwritten."));
            ((StackPanel)dialog.Content).Children.Add(new TextBlock
            {
                Text = $"Default location: {defaultFolder}",
                Style = (Style)Application.Current.Resources["SecondaryCaptionTextBlockStyle"],
                IsTextSelectionEnabled = true,
            });
            dialog.PrimaryButtonText = "Use default location";
            dialog.SecondaryButtonText = "Choose folder…";
            dialog.DefaultButton = ContentDialogButton.Primary;

            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary) return defaultFolder;
            if (result == ContentDialogResult.Secondary
                && await new FolderPicker(window) { Title = "Choose the data folder" }.PickSingleFolderAsync() is { } picked)
                return picked.Path;
        }
    }

    public enum Recovery { Quit, Snapshot, LastWritten }

    /// <summary>data.json can't be read: restore the newest snapshot or this PC's last save, or quit.</summary>
    public static async Task<Recovery> RecoverAsync(XamlRoot root, DataFileException error, string folder, SnapshotInfo? snapshot, DataHeader? lastWritten)
    {
        var paragraphs = new List<string>();
        if (error.NewerVersion)
            paragraphs.AddRange([$"{error.Message}.", "Update Cadence on this PC, then start it again."]);
        else
        {
            paragraphs.Add($"data.json in {folder} is damaged or incomplete.");
            if (snapshot is null && lastWritten is null)
                paragraphs.Add("There's no snapshot or earlier save on this PC to restore. Replace or repair data.json, then start the app again.");
            else
            {
                if (snapshot is not null) paragraphs.Add($"The newest snapshot is from {snapshot.TakenAt.ToLocalTime():g}.");
                if (lastWritten is not null) paragraphs.Add($"This PC last saved at {lastWritten.WrittenAt.ToLocalTime():g}.");
                paragraphs.Add("The damaged file is kept in the snapshots.");
            }
        }
        var content = Text([.. paragraphs]);
        if (!error.NewerVersion)
            content.Children.Add(new TextBlock { Text = error.Message, Style = (Style)Application.Current.Resources["SecondaryCaptionTextBlockStyle"], IsTextSelectionEnabled = true });

        var dialog = Create(root, "Your data can't be read", content);
        dialog.CloseButtonText = "Quit";
        if (!error.NewerVersion)
        {
            if (snapshot is not null) dialog.PrimaryButtonText = "Restore snapshot";
            if (lastWritten is not null) dialog.SecondaryButtonText = "Restore last save";
        }
        return await dialog.ShowAsync() switch
        {
            ContentDialogResult.Primary => Recovery.Snapshot,
            ContentDialogResult.Secondary => Recovery.LastWritten,
            _ => Recovery.Quit,
        };
    }

    /// <summary>Divergence. True = restore mine; false = use the current data.</summary>
    public static async Task<bool> RestoreMineAsync(XamlRoot root, Divergence divergence, string folder)
    {
        var mine = divergence.Mine;
        var what = $"Your last save on this PC (rev {mine.Revision}, {mine.WrittenAt.ToLocalTime():g})";
        var text = divergence.Current is { } current
            ? $"{what} isn't part of the current data (rev {current.Revision}, written by {current.WrittenByName}, {current.WrittenAt.ToLocalTime():g}). A sync may have put an older version back."
            : $"{what} is missing: there's no data.json in {folder}.";
        while (true)
        {
            var dialog = Create(root, "Your last save isn't in the current data", Text(text, "Whichever version you don't keep goes to a snapshot."));
            dialog.PrimaryButtonText = divergence.Current is null ? "Start empty" : "Use current data";
            dialog.SecondaryButtonText = "Restore mine";
            switch (await dialog.ShowAsync())
            {
                case ContentDialogResult.Primary: return false;
                case ContentDialogResult.Secondary: return true;
            }
        }
    }

    /// <summary>The data folder is missing or can't be read (e.g. Google Drive hasn't started yet). True = try again, false = quit.</summary>
    public static async Task<bool> RetryFolderAsync(XamlRoot root, string folder, string error)
    {
        var dialog = Create(root, "The data folder isn't available", Text(
            $"The dashboard can't open {folder}. If it's in Google Drive or on another drive, make sure that's running and connected.", error));
        dialog.PrimaryButtonText = "Try again";
        dialog.CloseButtonText = "Quit";
        dialog.DefaultButton = ContentDialogButton.Primary;
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    /// <summary>Loading failed for a reason we have no answer to; the app closes after this.</summary>
    public static async Task LoadFailedAsync(XamlRoot root, string error)
    {
        var dialog = Create(root, "Your data couldn't be loaded", Text("Nothing was changed. The log has the details.", error));
        dialog.CloseButtonText = "Quit";
        await dialog.ShowAsync();
    }

    /// <summary>Asks before something that can't easily be undone. Cancel is the default.</summary>
    internal static async Task<bool> ConfirmAsync(XamlRoot root, string title, string text, string yes)
    {
        var dialog = Create(root, title, Text(text));
        dialog.PrimaryButtonText = yes;
        dialog.CloseButtonText = "Cancel";
        // WinUI fails the app when a second dialog opens.
        if (Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Any(p => p.Child is ContentDialog)) return false;
        dialog.DefaultButton = ContentDialogButton.Close;
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    internal static ContentDialog Create(XamlRoot root, string title, UIElement content) => new()
    {
        XamlRoot = root,
        Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
        // Follow the theme of the window content (it can be forced with --theme).
        RequestedTheme = ((FrameworkElement)root.Content).ActualTheme,
        Title = title,
        Content = content,
    };

    internal static StackPanel Text(params string[] paragraphs)
    {
        var panel = new StackPanel { Spacing = 12 };
        foreach (var p in paragraphs) panel.Children.Add(new TextBlock { Text = p, TextWrapping = TextWrapping.Wrap });
        return panel;
    }
}
