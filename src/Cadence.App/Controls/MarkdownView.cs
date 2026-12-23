using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Cadence.Core.Model;

namespace Cadence.Controls;

/// <summary>Shows the Markdown subset of <see cref="Markdown"/>. Its checkboxes can be clicked.</summary>
public sealed partial class MarkdownView : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(MarkdownView),
        new PropertyMetadata("", (d, _) => ((MarkdownView)d).Build()));

    private readonly StackPanel _blocks = new() { Spacing = 8 };
    private List<MdBlock> _shown = [];

    public MarkdownView() => Content = _blocks;

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>A checkbox was clicked, on this line of the text.</summary>
    public event Action<int>? CheckToggled;

    private void Build()
    {
        // Blocks that stay the same keep their elements: ticking a checkbox shouldn't load the images again.
        var blocks = Markdown.Parse(Text);
        for (var i = 0; i < blocks.Count; i++)
        {
            if (i < _shown.Count && blocks[i] == _shown[i]) continue;
            if (i < _shown.Count) _blocks.Children[i] = Create(blocks[i]);
            else _blocks.Children.Add(Create(blocks[i]));
        }
        while (_blocks.Children.Count > blocks.Count) _blocks.Children.RemoveAt(_blocks.Children.Count - 1);
        _shown = blocks;
    }

    private FrameworkElement Create(MdBlock block)
    {
        switch (block.Kind)
        {
            case MdBlockKind.Rule:
                return new Border { Style = Resource("RuleStyle") };
            case MdBlockKind.Code:
                return new Border
                {
                    Style = Resource("CodeBlockStyle"),
                    Child = new TextBlock { Text = block.Text, FontFamily = Mono(), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
                };
            case MdBlockKind.Heading:
                return Paragraph(block.Text, block.Level switch { 1 => "SubtitleTextBlockStyle", 2 => "BodyLargeTextBlockStyle", _ => "BodyStrongTextBlockStyle" }, block.Level);
            case MdBlockKind.Check:
                var check = new CheckBox { IsChecked = block.Checked, MinWidth = 0, Width = 20, MinHeight = 0, Height = 20, Padding = new Thickness(0), Style = Resource("LeanCheckBoxStyle"), VerticalAlignment = VerticalAlignment.Top };
                AutomationProperties.SetName(check, block.Text);
                check.Click += (_, _) => CheckToggled?.Invoke(block.Line);
                return ListItem(block, check, 28);
            case MdBlockKind.Bullet:
                return ListItem(block, new TextBlock { Text = "•" }, 16);
            case MdBlockKind.Numbered:
                return ListItem(block, new TextBlock { Text = block.Marker }, 24);
            default:
                return Paragraph(block.Text, "BodyTextBlockStyle");
        }
    }

    private static Grid ListItem(MdBlock block, FrameworkElement marker, double markerWidth)
    {
        var text = Paragraph(block.Text, "BodyTextBlockStyle");
        Grid.SetColumn(text, 1);
        return new Grid
        {
            Margin = new Thickness(4 + 20 * block.Level, 0, 0, 0),
            ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto, MinWidth = markerWidth }, new ColumnDefinition() },
            Children = { marker, text },
        };
    }

    /// <summary>A text, or with images in it: the texts and images below each other.</summary>
    private static FrameworkElement Paragraph(string text, string style, int heading = 0)
    {
        var parts = Markdown.ParseInlines(text);
        if (!parts.Exists(p => p.Image is not null)) return Words(parts, style, heading);
        var panel = new StackPanel { Spacing = 8 };
        var words = new List<MdInline>();
        foreach (var part in parts)
        {
            if (part.Image is null) { words.Add(part); continue; }
            EndWords();
            panel.Children.Add(Picture(part.Image, part.Text));
        }
        EndWords();
        return panel;

        void EndWords()
        {
            // The line break between a text and its image isn't one to show.
            if (words.Count > 0) words[0] = words[0] with { Text = words[0].Text.TrimStart() };
            if (words.Count > 0) words[^1] = words[^1] with { Text = words[^1].Text.TrimEnd() };
            if (words.Exists(w => w.Text.Length > 0)) panel.Children.Add(Words(words, style, heading));
            words.Clear();
        }
    }

    /// <summary>
    /// An image from the assets, scaled down to the width there is, never up. Loaded in the background; a missing file (not
    /// synced yet) leaves a placeholder.
    /// </summary>
    private static Grid Picture(string asset, string description)
    {
        var name = description.Length > 0 ? description : "Image";
        var host = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        var source = new BitmapImage();
        var image = new Image { Stretch = Stretch.Uniform, Source = source };
        AutomationProperties.SetName(image, name);
        source.ImageOpened += (_, _) => image.MaxWidth = source.PixelWidth / (image.XamlRoot?.RasterizationScale ?? 1);
        source.ImageFailed += (_, _) => host.Children.Add(Placeholder(name));
        host.Children.Add(image);
        if (App.Data.Store is { } store) source.UriSource = new Uri(Path.Combine(store.AssetsFolder, asset));
        return host;
    }

    private static Border Placeholder(string name) => new()
    {
        Style = Resource("CodeBlockStyle"),
        Child = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                new FontIcon { Glyph = "\uE8B9", FontSize = 14, Style = Resource("SecondaryIconStyle") },
                new TextBlock { Text = $"{name}: not on this PC yet", Style = Resource("SecondaryCaptionTextBlockStyle") },
            },
        },
    };

    private static TextBlock Words(List<MdInline> parts, string style, int heading)
    {
        var block = new TextBlock { Style = Resource(style), TextWrapping = TextWrapping.Wrap };
        if (heading > 0)
        {
            block.FontWeight = FontWeights.SemiBold;
            AutomationProperties.SetHeadingLevel(block, (Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel)heading);
        }
        foreach (var part in parts)
        {
            var run = new Run { Text = part.Text };
            if (part.Bold) run.FontWeight = FontWeights.SemiBold;
            if (part.Italic) run.FontStyle = Windows.UI.Text.FontStyle.Italic;
            if (part.Strike) run.TextDecorations = Windows.UI.Text.TextDecorations.Strikethrough;
            if (part.Code) run.FontFamily = Mono();
            if (Markdown.SafeLink(part.Url) is { } uri)
            {
                var link = new Hyperlink { NavigateUri = uri, Inlines = { run } };
                ToolTipService.SetToolTip(link, uri.AbsoluteUri);
                block.Inlines.Add(link);
            }
            else block.Inlines.Add(run);
        }
        return block;
    }

    private static FontFamily Mono() => new("Cascadia Mono, Consolas");

    private static Style Resource(string key) => (Style)Application.Current.Resources[key];
}
