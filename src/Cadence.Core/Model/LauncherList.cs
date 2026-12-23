using System.Text.RegularExpressions;

namespace Cadence.Core.Model;

/// <summary>The launcher tiles: order, and what a typed target means.</summary>
public static partial class LauncherList
{
    public static List<Launcher> Ordered(DataPayload data) => [.. data.Launchers.OrderBy(l => l.SortOrder)];

    /// <summary>Adds a launcher at the end.</summary>
    public static void Add(DataPayload data, Launcher launcher)
    {
        launcher.SortOrder = data.Launchers.Select(l => l.SortOrder).DefaultIfEmpty(-1).Max() + 1;
        data.Launchers.Add(launcher);
    }

    /// <summary>Puts the launchers in the order of <paramref name="ids"/>; one that isn't in it goes to the end.</summary>
    public static void Reorder(DataPayload data, IReadOnlyList<Guid> ids)
    {
        var place = ids.Index().ToDictionary(x => x.Item, x => x.Index);
        var order = 0;
        foreach (var launcher in Ordered(data).OrderBy(l => place.GetValueOrDefault(l.Id, int.MaxValue)).ToList()) launcher.SortOrder = order++;
    }

    /// <summary>
    /// What was typed, pasted or picked: a path (<c>C:\…</c>, <c>\\server\…</c>, <c>%USERPROFILE%\…</c>, <c>shell:…</c>,
    /// also in quotes, as Explorer copies it) or a link (<c>youtube.com</c> becomes <c>https://youtube.com</c>; links of
    /// other apps, such as <c>steam://…</c>, are fine too). Null if it's neither.
    /// </summary>
    public static (LauncherKind Kind, string Target)? ParseTarget(string text)
    {
        text = text.Trim().Trim('"').Trim();
        if (text.Length == 0) return null;
        if (text[0] == '%' || text.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || Path.IsPathFullyQualified(text)) return (LauncherKind.Path, text);

        if (!Scheme().IsMatch(text))
        {
            // No scheme: a web address without https://, if it looks like one.
            var isLocal = LocalHost().IsMatch(text);
            if (!isLocal && !text.Split('/', '?', '#', ':')[0].Contains('.')) return null;
            text = (isLocal ? "http://" : "https://") + text;
        }
        if (text.Any(char.IsWhiteSpace) || !Uri.TryCreate(text, UriKind.Absolute, out var uri)) return null;
        if (uri.IsFile) return (LauncherKind.Path, uri.LocalPath);
        if (IsWeb(uri) && uri.Host.Trim('.').Length == 0) return null;
        return (LauncherKind.Url, text);
    }

    public static bool IsWeb(Uri uri) => uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps;

    /// <summary>A title made from the target alone: the site's name, or the file or folder name.</summary>
    public static string DefaultTitle(LauncherKind kind, string target)
    {
        if (kind == LauncherKind.Path)
        {
            var path = target.TrimEnd('\\', '/');
            var name = Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".lnk" or ".url" ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(path);
            return name.Length > 0 ? name : target;
        }
        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri)) return target;
        return WebPage.SiteName(uri);
    }

    /// <summary><c>name:</c> at the start, but not <c>localhost:3000</c> or <c>example.com:8080</c>.</summary>
    [GeneratedRegex(@"^[a-z][a-z0-9+.\-]+:(?!\d)", RegexOptions.IgnoreCase)]
    private static partial Regex Scheme();

    [GeneratedRegex(@"^(localhost|\d+\.\d+\.\d+\.\d+)(:\d+)?([/?#]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex LocalHost();
}
