using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Cadence.Core.Model;

namespace Cadence.Controls;

/// <summary>Shows the Markdown subset of <see cref="Markdown"/>. Its checkboxes can be clicked.</summary>
public sealed partial class MarkdownView : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(MarkdownView),
        new PropertyMetadata("", (d, _) => ((MarkdownView)d).Build()));

    private readonly StackPanel _blocks = new() { Spacing = 8 };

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
        _blocks.Children.Clear();
        foreach (var block in Markdown.Parse(Text)) _blocks.Children.Add(Create(block));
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
                var heading = Paragraph(block.Text, block.Level switch { 1 => "SubtitleTextBlockStyle", 2 => "BodyLargeTextBlockStyle", _ => "BodyStrongTextBlockStyle" });
                heading.FontWeight = FontWeights.SemiBold;
                AutomationProperties.SetHeadingLevel(heading, (Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel)block.Level);
                return heading;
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

    private static TextBlock Paragraph(string text, string style)
    {
        var block = new TextBlock { Style = Resource(style), TextWrapping = TextWrapping.Wrap };
        foreach (var part in Markdown.ParseInlines(text))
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
