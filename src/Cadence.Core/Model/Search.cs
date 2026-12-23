using System.Globalization;

namespace Cadence.Core.Model;

public enum SearchKind { Project, Epic, Task, Document }

/// <param name="Color">Of the project or epic (a task or document: its project's).</param>
/// <param name="Detail">Where it is, or the piece of the description that matches.</param>
public sealed record SearchHit(SearchKind Kind, Guid Id, string Title, string? Color, string Detail, bool HasDescription = false);

/// <summary>
/// The title bar's search: names, titles, descriptions and texts of projects, epics, tasks, quick items and documents.
/// Every word must be somewhere in it, in any order; case and accents don't matter. Groups aren't found, only their items.
/// </summary>
public static class Search
{
    public const int MaxNames = 5;
    public const int MaxTasks = 20;
    public const int MaxDocuments = 10;

    /// <summary>Projects, then epics, tasks and documents; the best matches first in each.</summary>
    public static List<SearchHit> Find(DataPayload data, string text)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        var projects = data.Projects.ToDictionary(p => p.Id);
        var epics = data.Epics.ToDictionary(e => e.Id);
        var hits = new List<SearchHit>();

        hits.AddRange(Best(data.Projects, p => p.Name, p => p.DescriptionMd)
            .OrderBy(x => x.Rank).ThenBy(x => x.Item.Status != ProjectStatus.Active).ThenBy(x => x.Item.SortOrder).Take(MaxNames)
            .Select(x => new SearchHit(SearchKind.Project, x.Item.Id, x.Item.Name, x.Item.Color, x.Snippet ?? x.Item.Status.ToString(), x.Item.DescriptionMd is not null)));

        hits.AddRange(Best(data.Epics.Where(e => projects.ContainsKey(e.ProjectId)), e => e.Name, e => e.DescriptionMd)
            .OrderBy(x => x.Rank).ThenBy(x => projects[x.Item.ProjectId].Status != ProjectStatus.Active).ThenBy(x => x.Item.SortOrder).Take(MaxNames)
            .Select(x => new SearchHit(SearchKind.Epic, x.Item.Id, x.Item.Name, x.Item.Color, x.Snippet ?? projects[x.Item.ProjectId].Name, x.Item.DescriptionMd is not null)));

        hits.AddRange(Best(data.Tasks.Where(t => t.Kind != TaskKind.Group), t => t.Title, t => t.DescriptionMd)
            .OrderBy(x => x.Rank).ThenBy(x => x.Item.CompletedAt is not null).ThenByDescending(x => x.Item.UpdatedAt).Take(MaxTasks)
            .Select(x => new SearchHit(SearchKind.Task, x.Item.Id, x.Item.Title,
                x.Item.ProjectId is { } id ? projects.GetValueOrDefault(id)?.Color : null,
                x.Snippet ?? Where(x.Item), x.Item.DescriptionMd is not null)));

        hits.AddRange(Best(data.Documents.Where(d => projects.ContainsKey(d.ProjectId)), d => d.Title, d => d.TextMd)
            .OrderBy(x => x.Rank).ThenByDescending(x => x.Item.CreatedAt).Take(MaxDocuments)
            .Select(x => new SearchHit(SearchKind.Document, x.Item.Id, DocumentList.TitleOf(x.Item), projects[x.Item.ProjectId].Color,
                x.Snippet ?? projects[x.Item.ProjectId].Name)));
        return hits;

        IEnumerable<(T Item, int Rank, string? Snippet)> Best<T>(IEnumerable<T> items, Func<T, string> title, Func<T, string?> text)
        {
            foreach (var item in items)
            {
                if (Matches(title(item), words)) yield return (item, Rank(title(item), words), null);
                else if (text(item) is { } md && Markdown.WithoutImages(md) is var plain && Matches($"{title(item)}\n{plain}", words))
                    yield return (item, 3, Snippet(plain, words));
            }
        }

        string Where(TaskItem task)
        {
            if (task.Kind == TaskKind.Quick) return $"{task.ScheduledDate?.ToString("ddd d MMM yyyy", CultureInfo.InvariantCulture)}{(task.CompletedAt is null ? "" : " · Done")}";
            var project = task.ProjectId is { } p ? projects.GetValueOrDefault(p)?.Name : null;
            var epic = task.EpicId is { } e ? epics.GetValueOrDefault(e)?.Name : null;
            return string.Join(" · ", new[] { project, epic, task.Status == TaskItemStatus.Done ? "Done" : null }.Where(s => !string.IsNullOrEmpty(s)));
        }
    }

    private static bool Matches(string text, string[] words) => Array.TrueForAll(words, w => IndexOf(text, w) >= 0);

    /// <summary>0: starts with the first word, 1: it starts a word somewhere, 2: it's inside one.</summary>
    private static int Rank(string text, string[] words)
    {
        for (var at = IndexOf(text, words[0]); at >= 0;)
        {
            if (at == 0) return 0;
            if (!char.IsLetterOrDigit(text[at - 1])) return 1;
            var next = IndexOf(text[(at + 1)..], words[0]);
            at = next < 0 ? -1 : at + 1 + next;
        }
        return 2;
    }

    private static int IndexOf(string text, string word) =>
        CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);

    /// <summary>The line of the description with the first word that's in it, without formatting, cut to around that word.</summary>
    private static string Snippet(string description, string[] words)
    {
        var word = Array.Find(words, w => IndexOf(description, w) >= 0)!; // there is one: the title alone didn't match
        var at = IndexOf(description, word);
        var end = description.IndexOf('\n', at);
        var line = description[(description.LastIndexOf('\n', at) + 1)..(end < 0 ? description.Length : end)];
        // A word that's only in the formatting (the address of a link) shows the line as it was typed.
        var plain = Markdown.Preview(line);
        if (IndexOf(plain, word) >= 0) line = plain;
        var start = Math.Max(0, IndexOf(line, word) - 30);
        return (start > 0 ? "…" : "") + line[start..Math.Min(line.Length, start + 200)].Trim();
    }
}
