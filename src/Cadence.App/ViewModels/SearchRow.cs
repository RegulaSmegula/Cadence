using Microsoft.UI.Xaml.Media;
using Cadence.Core.Model;

namespace Cadence.ViewModels;

/// <summary>A result of the title bar's search. The first of each type also has the type's name; no hit: "No results".</summary>
public sealed partial class SearchRow(SearchHit? hit, string heading)
{
    internal SearchHit? Hit { get; } = hit;
    public string Heading { get; } = heading;
    public string Title => Hit?.Title ?? "No results";
    public string Detail => Hit?.Detail ?? "";
    public string Glyph => Hit?.Kind switch { SearchKind.Project => "\uE8B7", SearchKind.Epic => "\uE8EC", SearchKind.Task => "\uE73A", SearchKind.Document => "\uE8A5", _ => "" };
    public bool HasDescription => Hit is { HasDescription: true };
    /// <summary>The colour of the project or epic (a task or document: its project's); none for a quick item.</summary>
    public SolidColorBrush? Brush { get; } = hit?.Color is { } color ? Ui.Brush(color) : null;

    internal static List<SearchRow> Find(DataPayload data, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        SearchKind? last = null;
        var rows = new List<SearchRow>();
        foreach (var hit in Search.Find(data, text))
        {
            rows.Add(new(hit, hit.Kind == last ? "" : $"{hit.Kind}s"));
            last = hit.Kind;
        }
        return rows.Count > 0 ? rows : [new(null, "")];
    }

    /// <summary>For Narrator and UI automation.</summary>
    public override string ToString() => Hit is null ? Title : $"{Hit.Kind}: {Title}{(Detail.Length > 0 ? $", {Detail}" : "")}{(HasDescription ? ", has a description" : "")}";
}
