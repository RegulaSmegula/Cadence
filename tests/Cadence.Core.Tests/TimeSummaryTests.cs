using Cadence.Core.Model;

namespace Cadence.Core.Tests;

public class TimeSummaryTests
{
    private static readonly TimeZoneInfo Amsterdam = TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam");
    private static readonly DateOnly Monday = new(2026, 12, 21);

    private static TaskItem Tracked(params (string Start, string End)[] sessions) => new()
    {
        Kind = TaskKind.Project,
        ManualAdjustmentMinutes = 600,
        Sessions = [.. sessions.Select(s => new TimeSession { Start = DateTimeOffset.Parse(s.Start).ToUniversalTime(), End = DateTimeOffset.Parse(s.End).ToUniversalTime() })],
    };

    [Fact]
    public void Only_the_part_of_a_session_inside_the_local_week_counts()
    {
        var task = Tracked(
            ("2026-12-20T23:00+01:00", "2026-12-21T02:00+01:00"), // over the start: 2 h inside
            ("2026-12-23T10:00+01:00", "2026-12-23T11:30+01:00"),
            ("2026-12-27T23:15+01:00", "2026-12-28T04:00+01:00"), // over the end: 45 min inside
            ("2026-12-29T10:00+01:00", "2026-12-29T11:00+01:00"));
        Assert.Equal(4.25, TimeSummary.WeekHours([task], Monday, Amsterdam), 6);
        Assert.Equal(1, TimeSummary.WeekHours([task], Monday.AddDays(-7), Amsterdam), 6);
        Assert.Equal(5, TimeSummary.WeekHours([task], Monday.AddDays(7), Amsterdam), 6);
    }

    [Fact]
    public void A_week_with_a_clock_change_ends_at_local_midnight()
    {
        // The clocks go back on Sunday 25 October 2026, so that week is an hour longer.
        var all = Tracked(("2026-10-18T00:00+02:00", "2026-10-27T00:00+01:00"));
        Assert.Equal(169, TimeSummary.WeekHours([all], new DateOnly(2026, 10, 19), Amsterdam), 6);
    }

    [Fact]
    public void Tasks_without_an_epic_come_last_and_only_if_there_are_any()
    {
        var data = new DataPayload();
        var project = new Project { Name = "p" };
        ProjectList.Add(data, project);
        var epic = new Epic { ProjectId = project.Id, Name = "e" };
        ProjectList.Add(data, epic);
        Assert.Equal([epic], TimeSummary.ByEpic(data, project.Id).Select(x => x.Epic));
        ProjectList.AddTask(data, project, null, "loose", DateTimeOffset.UtcNow);
        Assert.Equal([epic, null], TimeSummary.ByEpic(data, project.Id).Select(x => x.Epic));
    }
}
