using System.Text;
using System.Text.RegularExpressions;

namespace Cadence.Core.Model;

public enum MdBlockKind { Paragraph, Heading, Bullet, Numbered, Check, Code, Rule }

/// <summary>
/// One block. Level: heading 1–6, or a list item's nesting (0 = top). Marker: the number of a numbered item.
/// Line: the source line, so a checkbox can be toggled in the text.
/// </summary>
public sealed record MdBlock(MdBlockKind Kind, string Text, int Level = 0, string Marker = "", bool Checked = false, int Line = 0);

/// <summary>A piece of text with its formatting; Url is set for links, Image (an asset's file name, with Text as its description) for images.</summary>
public readonly record struct MdInline(string Text, bool Bold = false, bool Italic = false, bool Code = false, bool Strike = false, string? Url = null, string? Image = null);

/// <summary>
/// The Markdown subset of descriptions and documents: headings, lists, checkboxes, bold/italic/strikethrough, code,
/// links, rules and images from the data folder. Anything else shows as plain text. No tables, quotes or HTML.
/// </summary>
public static partial class Markdown
{
    [GeneratedRegex(@"^(#{1,6})\s+(.+?)\s*#*$")] private static partial Regex Heading();
    [GeneratedRegex(@"^(\s*)(?:[-*+])\s+\[([ xX])\]\s+(.*)$")] private static partial Regex Check();
    [GeneratedRegex(@"^(\s*)[-*+]\s+(.*)$")] private static partial Regex Bullet();
    [GeneratedRegex(@"^(\s*)(\d{1,4})[.)]\s+(.*)$")] private static partial Regex Numbered();
    [GeneratedRegex(@"^\s*([-*_])(?:\s*\1){2,}\s*$")] private static partial Regex Rule();

    // Order matters: code first (nothing is formatted inside it), then images and links, then the longest emphasis markers.
    [GeneratedRegex(@"`(?<code>[^`]+)`"
        + @"|!\[(?<alt>[^\]]*)\]\((?<src>[^)\s]+)\)"
        + @"|\[(?<text>[^\]]+)\]\((?<url>[^)\s]+)\)"
        + @"|(?<auto>https?://[^\s<>]*[^\s<>.,;:!?)\]'""*_])"
        + @"|(?<!\w)(?<m>\*\*\*|___)(?=\S)(?<both>.+?)(?<=\S)\k<m>(?!\w)"
        + @"|(?<b>\*\*|__)(?=\S)(?<bold>.+?)(?<=\S)\k<b>(?![*_])"
        + @"|~~(?=\S)(?<strike>.+?)(?<=\S)~~"
        + @"|(?<![\w*_])(?<i>[*_])(?=\S)(?<italic>.+?)(?<=\S)\k<i>(?![\w*_])")]
    private static partial Regex Inline();

    [GeneratedRegex(@"!\[(?<alt>[^\]]*)\]\([^)\s]+\)")] private static partial Regex ImageReference();
    [GeneratedRegex(@"^assets/(?<name>[\w-]+\.(?:png|jpe?g))$")] private static partial Regex Asset();

    public static List<MdBlock> Parse(string? text)
    {
        var blocks = new List<MdBlock>();
        var paragraph = new StringBuilder();
        var lines = SplitLines(text);
        void EndParagraph()
        {
            if (paragraph.Length > 0) blocks.Add(new MdBlock(MdBlockKind.Paragraph, paragraph.ToString()));
            paragraph.Clear();
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                EndParagraph();
                var code = new List<string>();
                var start = i;
                while (++i < lines.Length && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal)) code.Add(lines[i]);
                blocks.Add(new MdBlock(MdBlockKind.Code, string.Join('\n', code), Line: start));
            }
            else if (string.IsNullOrWhiteSpace(line)) EndParagraph();
            else if (Heading().Match(line) is { Success: true } h)
                Add(new MdBlock(MdBlockKind.Heading, h.Groups[2].Value, h.Groups[1].Length, Line: i));
            else if (Rule().IsMatch(line))
                Add(new MdBlock(MdBlockKind.Rule, "", Line: i));
            else if (Check().Match(line) is { Success: true } c)
                Add(new MdBlock(MdBlockKind.Check, c.Groups[3].Value, Nesting(c.Groups[1].Value), Checked: c.Groups[2].Value != " ", Line: i));
            else if (Bullet().Match(line) is { Success: true } b)
                Add(new MdBlock(MdBlockKind.Bullet, b.Groups[2].Value, Nesting(b.Groups[1].Value), Line: i));
            else if (Numbered().Match(line) is { Success: true } n)
                Add(new MdBlock(MdBlockKind.Numbered, n.Groups[3].Value, Nesting(n.Groups[1].Value), n.Groups[2].Value + ".", Line: i));
            else
            {
                // A single line break stays a line break (as in chat apps), which is what people expect of notes.
                if (paragraph.Length > 0) paragraph.Append('\n');
                paragraph.Append(line.Trim());
            }
        }
        EndParagraph();
        return blocks;

        void Add(MdBlock block)
        {
            EndParagraph();
            blocks.Add(block);
        }
    }

    public static List<MdInline> ParseInlines(string text) => [.. Inlines(text, default)];

    private static IEnumerable<MdInline> Inlines(string text, MdInline style)
    {
        var at = 0;
        foreach (Match m in Inline().Matches(text))
        {
            if (m.Index > at) yield return style with { Text = text[at..m.Index] };
            at = m.Index + m.Length;
            var g = m.Groups;
            if (g["code"].Success) yield return style with { Text = g["code"].Value, Code = true };
            else if (g["src"].Success)
            {
                var (alt, source) = (g["alt"].Value, g["src"].Value);
                // Anything but our own assets isn't loaded: it shows as a link.
                yield return Asset().Match(source) is { Success: true } asset
                    ? style with { Text = alt, Image = asset.Groups["name"].Value }
                    : style with { Text = alt.Length > 0 ? alt : source, Url = source };
            }
            else if (g["auto"].Success) yield return style with { Text = g["auto"].Value, Url = g["auto"].Value };
            else
            {
                var (inner, next) =
                    g["url"].Success ? (g["text"].Value, style with { Url = g["url"].Value }) :
                    g["both"].Success ? (g["both"].Value, style with { Bold = true, Italic = true }) :
                    g["bold"].Success ? (g["bold"].Value, style with { Bold = true }) :
                    g["strike"].Success ? (g["strike"].Value, style with { Strike = true }) :
                    (g["italic"].Value, style with { Italic = true });
                foreach (var part in Inlines(inner, next)) yield return part;
            }
        }
        if (at < text.Length) yield return style with { Text = text[at..] };
    }

    /// <summary>The Markdown for an image in the data folder's assets/: a relative path, so it works on every PC.</summary>
    public static string Image(string asset, string description) =>
        $"![{string.Concat(description.Select(ch => ch is '[' or ']' || char.IsControl(ch) ? ' ' : ch)).Trim()}](assets/{asset})";

    /// <summary>The text with only the descriptions of its images, for searching: a file name is a long random number.</summary>
    public static string WithoutImages(string text) => text.Contains("](", StringComparison.Ordinal) ? ImageReference().Replace(text, "${alt}") : text;

    /// <summary>The first line with text in it, without formatting; empty if there is none.</summary>
    public static string Preview(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        if (text.Length > 1000) text = text[..1000]; // it's for one line in a list
        return Parse(text).Where(b => b.Kind != MdBlockKind.Rule).SelectMany(b => b.Text.Split('\n'))
            .Select(line => string.Concat(ParseInlines(line).Where(i => i.Image is null).Select(i => i.Text)).Trim())
            .FirstOrDefault(line => line.Length > 0, "");
    }

    /// <summary>Flips the <c>[ ]</c> / <c>[x]</c> of the checkbox on a source line.</summary>
    public static string ToggleCheck(string text, int line)
    {
        var lines = SplitLines(text);
        if (line < 0 || line >= lines.Length || Check().Match(lines[line]) is not { Success: true } m) return text;
        var at = m.Groups[2].Index;
        lines[line] = lines[line][..at] + (m.Groups[2].Value == " " ? "x" : " ") + lines[line][(at + 1)..];
        return string.Join('\n', lines);
    }

    /// <summary>A link that may be opened: http, https or mailto; <c>example.com</c> gets https. Null for anything else.</summary>
    public static Uri? SafeLink(string? url)
    {
        url = url?.Trim();
        if (string.IsNullOrEmpty(url)) return null;
        if (!url.Contains(':') && url.Contains('.')) url = "https://" + url;
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is ("http" or "https" or "mailto") ? uri : null;
    }

    /// <summary>TextBox uses \r for line breaks; files may have \r\n or \n.</summary>
    private static string[] SplitLines(string? text) => (text ?? "").ReplaceLineEndings("\n").Split('\n');

    private static int Nesting(string indent) => Math.Min(4, indent.Sum(ch => ch == '\t' ? 4 : 1) / 2);
}
