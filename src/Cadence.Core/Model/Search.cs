using System.Globalization;

namespace Cadence.Core.Model;

public enum SearchKind { Project, Epic, Task }

/// <param name="Color">Of the project or epic (a task: its project's).</param>
/// <param name="Detail">Where it is, or the piece of the description that matches.</param>
public sealed record SearchHit(SearchKind Kind, Guid Id, string Title, string? Color, string Detail, bool HasDescription = false);

/// <summary>
/// The title bar's search: project and epic names, and titles and descriptions of tasks and quick items.
/// Every word must be somewhere in it, in any order; case and accents don't matter. Groups aren't found, only their items.
/// </summary>
public static class Search
{
    public const int MaxNames = 5;
    public const int MaxTasks = 20;

    /// <summary>Projects, then epics, then tasks; the best matches first in each.</summary>
    public static List<SearchHit> Find(DataPayload data, string text)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        var projects = data.Projects.ToDictionary(p => p.Id);
        var epics = data.Epics.ToDictionary(e => e.Id);
        var hits = new List<SearchHit>();

        hits.AddRange(data.Projects.Where(p => Matches(p.Name, words))
            .OrderBy(p => Rank(p.Name, words)).ThenBy(p => p.Status != ProjectStatus.Active).ThenBy(p => p.SortOrder).Take(MaxNames)
            .Select(p => new SearchHit(SearchKind.Project, p.Id, p.Name, p.Color, p.Status.ToString())));

        hits.AddRange(data.Epics.Where(e => Matches(e.Name, words) && projects.ContainsKey(e.ProjectId))
            .OrderBy(e => Rank(e.Name, words)).ThenBy(e => projects[e.ProjectId].Status != ProjectStatus.Active).ThenBy(e => e.SortOrder).Take(MaxNames)
            .Select(e => new SearchHit(SearchKind.Epic, e.Id, e.Name, e.Color, projects[e.ProjectId].Name)));

        hits.AddRange(data.Tasks.Where(t => t.Kind != TaskKind.Group)
            .Select(t => (Task: t, InTitle: Matches(t.Title, words)))
            .Where(x => x.InTitle || (x.Task.DescriptionMd is { } md && Matches($"{x.Task.Title}\n{md}", words)))
            .OrderBy(x => x.InTitle ? Rank(x.Task.Title, words) : 3).ThenBy(x => x.Task.CompletedAt is not null).ThenByDescending(x => x.Task.UpdatedAt).Take(MaxTasks)
            .Select(x => new SearchHit(SearchKind.Task, x.Task.Id, x.Task.Title,
                x.Task.ProjectId is { } id ? projects.GetValueOrDefault(id)?.Color : null,
                x.InTitle ? Where(x.Task) : Snippet(x.Task.DescriptionMd!, words), x.Task.DescriptionMd is not null)));
        return hits;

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

    /// <summary>The line of the description with the first word that's in it, cut to around that word.</summary>
    private static string Snippet(string description, string[] words)
    {
        var at = words.Select(w => IndexOf(description, w)).First(i => i >= 0);
        var start = description.LastIndexOf('\n', at) + 1;
        var end = description.IndexOf('\n', at);
        if (end < 0) end = description.Length;
        var cut = start < at - 30;
        if (cut) start = at - 30;
        return (cut ? "…" : "") + description[start..Math.Min(end, start + 200)].Trim();
    }
}
