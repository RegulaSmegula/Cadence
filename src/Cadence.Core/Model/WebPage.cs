using System.Net;
using System.Text.RegularExpressions;

namespace Cadence.Core.Model;

/// <summary>Reads a web page's icons and name from its HTML, for a launcher tile.</summary>
public static partial class WebPage
{
    /// <summary>
    /// The icons the page names, best first for a tile: icons of 48 px and up (largest first), then the
    /// apple-touch-icon (large, but with a filled background), then the rest. SVG is left out: Windows can't decode it.
    /// </summary>
    public static List<Uri> Icons(string html, Uri page)
    {
        var root = BaseTag().Match(html) is { Success: true } b && Uri.TryCreate(page, Attribute(b.Value, "href"), out var baseUri) ? baseUri : page;
        var found = new List<(Uri Uri, int Rank, int Size)>();
        foreach (Match link in LinkTag().Matches(html))
        {
            var rel = (Attribute(link.Value, "rel") ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var touch = rel.Any(r => r.StartsWith("apple-touch-icon", StringComparison.Ordinal));
            if (!touch && !rel.Contains("icon")) continue;
            if (Attribute(link.Value, "href") is not { Length: > 0 } href || !Uri.TryCreate(root, href, out var uri) || !LauncherList.IsWeb(uri)) continue;
            if (Attribute(link.Value, "type")?.Contains("svg", StringComparison.OrdinalIgnoreCase) == true
                || uri.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) continue;
            var size = Size().Matches(Attribute(link.Value, "sizes") ?? "").Select(m => int.Parse(m.Groups[1].Value)).DefaultIfEmpty(0).Max();
            found.Add((uri, touch ? 1 : size >= 48 ? 0 : 2, size));
        }
        return [.. found.OrderBy(f => f.Rank).ThenByDescending(f => f.Size).Select(f => f.Uri).Distinct()];
    }

    /// <summary>
    /// The site's name: the part of the page title that is also in the address ("Miro" from "Boards | Miro" on miro.com),
    /// else its og:site_name, else a name made from the address.
    /// </summary>
    public static string Name(string html, Uri page)
    {
        var labels = page.Host.ToLowerInvariant().Split('.');
        var title = WebUtility.HtmlDecode(TitleTag().Match(html).Groups[1].Value);
        foreach (var part in TitleSeparator().Split(title).Select(p => p.Trim()))
            if (labels.Contains(part.Replace(" ", "").ToLowerInvariant())) return part;
        foreach (Match meta in MetaTag().Matches(html))
            if ((Attribute(meta.Value, "property") ?? Attribute(meta.Value, "name")) is "og:site_name"
                && Attribute(meta.Value, "content")?.Trim() is { Length: > 0 and <= 40 } name) return name;
        return SiteName(page);
    }

    /// <summary><c>https://www.youtube.com/…</c> → <c>Youtube</c>, <c>mail.google.com</c> → <c>Google Mail</c>.</summary>
    public static string SiteName(Uri uri)
    {
        if (!LauncherList.IsWeb(uri)) return Capital(uri.Scheme);
        var host = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
        if (uri.HostNameType != UriHostNameType.Dns) return host;
        var labels = host.Split('.');
        if (labels.Length == 1) return Capital(host);
        // Without the ending: .com, or .co.uk.
        var keep = labels.Length > 2 && labels[^2] is ("co" or "com" or "org" or "ac" or "gov") ? labels.Length - 2 : labels.Length - 1;
        return string.Join(' ', labels[..keep].Reverse().Select(Capital));
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>An attribute's value from the text of a tag, decoded; null if it isn't there.</summary>
    private static string? Attribute(string tag, string name)
    {
        foreach (Match a in AttributePair().Matches(tag))
            if (a.Groups["name"].Value.Equals(name, StringComparison.OrdinalIgnoreCase)) return WebUtility.HtmlDecode(a.Groups["value"].Value).Trim();
        return null;
    }

    [GeneratedRegex(@"<link\b(?:[^>""']|""[^""]*""|'[^']*')*>", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex LinkTag();
    [GeneratedRegex(@"<meta\b(?:[^>""']|""[^""]*""|'[^']*')*>", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex MetaTag();
    [GeneratedRegex(@"<base\b(?:[^>""']|""[^""]*""|'[^']*')*>", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex BaseTag();
    [GeneratedRegex(@"<title\b[^>]*>([^<]*)<", RegexOptions.IgnoreCase)]
    private static partial Regex TitleTag();
    [GeneratedRegex(@"\s[|\-–—·•:]\s|:\s")]
    private static partial Regex TitleSeparator();
    [GeneratedRegex(@"(?<name>[a-z:\-]+)\s*=\s*(?:""(?<value>[^""]*)""|'(?<value>[^']*)'|(?<value>[^\s""'>]+))", RegexOptions.IgnoreCase)]
    private static partial Regex AttributePair();
    [GeneratedRegex(@"(\d{1,4})x\d{1,4}", RegexOptions.IgnoreCase)]
    private static partial Regex Size();
}
