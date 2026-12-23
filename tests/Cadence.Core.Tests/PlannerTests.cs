using Cadence.Core.Model;

namespace Cadence.Core.Tests;

public class PlannerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 23);

    private static (DataPayload Data, Project Project) Sample()
    {
        var data = new DataPayload();
        var project = new Project { Name = "Lighthouse" };
        ProjectList.Add(data, project);
        return (data, project);
    }

    private static TaskItem Add(DataPayload data, Project project, string title, DateOnly day, Epic? epic = null) =>
        Planner.AddTask(data, project, epic, title, day, Now)!;

    private static string Titles(DataPayload data, DateOnly day) => string.Concat(Planner.Day(data, day).Select(t => t.Title));

    [Fact]
    public void A_day_has_its_own_order_apart_from_the_board()
    {
        var (data, project) = Sample();
        var a = Add(data, project, "a", Today);
        var b = Add(data, project, "b", Today);
        var c = Add(data, project, "c", Today.AddDays(1));
        var board = data.Tasks.Select(t => t.SortOrder).ToList();

        Planner.Schedule(data, c, Today, b.Id, Now);
        Assert.Equal("acb", Titles(data, Today));
        Planner.Schedule(data, a, Today, null, Now);
        Assert.Equal("cba", Titles(data, Today));
        Planner.Schedule(data, b, Today, b.Id, Now); // dropped on its own gap
        Assert.Equal("cba", Titles(data, Today));
        Planner.Schedule(data, b, null, null, Now);
        Assert.Equal("ca", Titles(data, Today));
        Assert.Null(b.ScheduledDate);
        Assert.Equal(board, data.Tasks.Select(t => t.SortOrder));
    }

    [Fact]
    public void Quick_items_are_not_in_the_planner()
    {
        var (data, _) = Sample();
        var quick = QuickList.Add(data, Today, null, "Gym", Now)!;
        Assert.Empty(Planner.Day(data, Today));
        Assert.Throws<InvalidOperationException>(() => Planner.Schedule(data, quick, Today, null, Now));
    }

    [Fact]
    public void A_new_task_joins_the_active_sprint()
    {
        var (data, project) = Sample();
        Assert.Null(Add(data, project, "no sprint", Today).SprintId);
        Assert.Null(Planner.AddTask(data, project, null, "  ", Today, Now));

        var sprint = SprintList.Draft(data, project.Id, Today);
        data.Sprints.Add(sprint);
        DataRules.StartSprint(data, sprint);
        var task = Add(data, project, "x", Today);
        Assert.Equal((sprint.Id, TaskItemStatus.ToDo, Today), (task.SprintId!.Value, task.Status, task.ScheduledDate!.Value));
        Assert.Empty(DataRules.Validate(data));
    }

    [Fact]
    public void Overdue_until_done()
    {
        var (data, project) = Sample();
        var task = Add(data, project, "a", Today);
        Assert.False(Planner.IsOverdue(task, Today));
        Assert.True(Planner.IsOverdue(task, Today.AddDays(1)));
        ProjectList.SetStatus(data, task, TaskItemStatus.Done, Now);
        Assert.False(Planner.IsOverdue(task, Today.AddDays(1)));
    }

    [Fact]
    public void Pickable_has_the_open_tasks_of_active_sprints_by_epic()
    {
        var (data, project) = Sample();
        var idle = new Project { Name = "No sprint" };
        ProjectList.Add(data, idle);
        ProjectList.AddTask(data, idle, null, "hidden", Now);
        var epic = new Epic { ProjectId = project.Id, Name = "Thesis" };
        ProjectList.Add(data, epic);
        var sprint = SprintList.Draft(data, project.Id, Today);
        data.Sprints.Add(sprint);
        DataRules.StartSprint(data, sprint);
        SprintList.AddTask(data, sprint, TaskItemStatus.ToDo, "loose", Now);
        SprintList.AddTask(data, sprint, TaskItemStatus.Done, "done", Now);
        DataRules.SetEpic(SprintList.AddTask(data, sprint, TaskItemStatus.ToDo, "write", Now)!, epic, Now);
        ProjectList.AddTask(data, project, epic, "backlog", Now);

        var (picked, epics) = Assert.Single(Planner.Pickable(data));
        Assert.Equal(project, picked);
        Assert.Equal(["Thesis: write", "-: loose"], epics.Select(e => $"{e.Epic?.Name ?? "-"}: {string.Join(",", e.Tasks.Select(t => t.Title))}"));

        Assert.Equal("write", Planner.PickableNamed(data, " Write ")?.Title);
        Assert.Null(Planner.PickableNamed(data, "writ"));
        Assert.Null(Planner.PickableNamed(data, "done"));
        Assert.Null(Planner.PickableNamed(data, "backlog"));

        project.Status = ProjectStatus.Done;
        Assert.Empty(Planner.Pickable(data));
    }

    [Fact]
    public void Sprints_of_a_week_and_their_first_and_last_day()
    {
        var (data, project) = Sample();
        var monday = new DateOnly(2026, 12, 21);
        Sprint S(string name, int start, int end, SprintState state, DateTimeOffset? completed = null)
        {
            var sprint = new Sprint { ProjectId = project.Id, Name = name, Start = monday.AddDays(start), End = monday.AddDays(end), State = state, CompletedAt = completed };
            data.Sprints.Add(sprint);
            return sprint;
        }
        var early = S("early", -14, 4, SprintState.Completed, Now.AddDays(-3)); // completed on Sunday the 20th, before its planned end
        var active = S("active", 0, 6, SprintState.Active);
        var next = S("next", 7, 20, SprintState.Planned);

        Assert.Equal([active], Planner.SprintsIn(data, monday, Today));
        Assert.Equal([early], Planner.SprintsIn(data, monday.AddDays(-7), Today));
        Assert.Equal([(early, true)], Planner.SprintEdges(data, monday.AddDays(-1)));
        Assert.Equal([(active, false)], Planner.SprintEdges(data, monday));
        Assert.Equal([(active, true)], Planner.SprintEdges(data, monday.AddDays(6)));
        Assert.Empty(Planner.SprintEdges(data, monday.AddDays(4)));

        // Not completed in time: it's still the sprint we're in, next to the planned one, but not of later weeks.
        var late = monday.AddDays(8);
        Assert.False(Planner.IsOverdue(active, active.End));
        Assert.True(Planner.IsOverdue(active, late));
        Assert.Equal([active, next], Planner.SprintsIn(data, monday.AddDays(7), late));
        Assert.Equal([next], Planner.SprintsIn(data, monday.AddDays(14), late));

        // Started before its planned first day: we're in it already.
        Assert.Equal([active, early], Planner.SprintsIn(data, monday.AddDays(-7), monday.AddDays(-2)));

        project.Status = ProjectStatus.Done;
        Assert.Empty(Planner.SprintsIn(data, monday, Today));
    }

    [Fact]
    public void Deadlines_are_unfinished_epics_within_14_days_or_overdue()
    {
        var (data, project) = Sample();
        Epic E(string name, int days)
        {
            var epic = new Epic { ProjectId = project.Id, Name = name, DueDate = Today.AddDays(days) };
            ProjectList.Add(data, epic);
            return epic;
        }
        var far = E("far", 15);
        var edge = E("edge", 14);
        var soon = E("soon", 3);
        var late = E("late", -1);
        var finished = E("finished", -2);
        ProjectList.SetStatus(data, Add(data, project, "x", Today, finished), TaskItemStatus.Done, Now);

        Assert.Equal([late, soon, edge], Planner.Deadlines(data, Today));
        Assert.Equal([DueState.Normal, DueState.Normal, DueState.Soon, DueState.Overdue, DueState.Normal],
            new[] { far, edge, soon, late, finished }.Select(e => Planner.DueStateOf(data, e, Today)));
        Assert.Equal(DueState.None, Planner.DueStateOf(data, new Epic(), Today));
        Assert.Equal([finished], Planner.DueOn(data, Today.AddDays(-2)));

        project.Status = ProjectStatus.Backlog;
        Assert.Empty(Planner.Deadlines(data, Today));
        Assert.Empty(Planner.DueOn(data, Today.AddDays(3)));
    }
}
