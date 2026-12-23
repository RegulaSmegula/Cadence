namespace Cadence.Core.Model;

/// <summary>Tracked time per epic.</summary>
public static class TimeSummary
{
    /// <summary>A project's epics in order, then null (no epic) if a task has none, each with its tasks.</summary>
    public static List<(Epic? Epic, List<TaskItem> Tasks)> ByEpic(DataPayload data, Guid projectId)
    {
        var tasks = ProjectList.Tasks(data, projectId);
        return [.. ProjectList.Epics(data, projectId).Append<Epic?>(null)
            .Select(e => (e, tasks.Where(t => t.EpicId == e?.Id).ToList())).Where(x => x.e is not null || x.Item2.Count > 0)];
    }

    /// <summary>
    /// The hours tracked in the week from <paramref name="monday"/>, in the given time zone; of a session across its start
    /// or end only the part inside. Manual adjustments have no date and aren't in it.
    /// </summary>
    public static double WeekHours(IEnumerable<TaskItem> tasks, DateOnly monday, TimeZoneInfo zone)
    {
        var (from, to) = (Midnight(monday), Midnight(monday.AddDays(7)));
        return tasks.SelectMany(t => t.Sessions)
            .Sum(s => Math.Max(0, ((s.End < to ? s.End : to) - (s.Start > from ? s.Start : from)).TotalHours));

        DateTimeOffset Midnight(DateOnly day)
        {
            var local = day.ToDateTime(TimeOnly.MinValue);
            return new DateTimeOffset(local, zone.GetUtcOffset(local));
        }
    }
}
