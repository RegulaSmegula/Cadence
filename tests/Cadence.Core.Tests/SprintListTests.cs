using Cadence.Core.Model;

namespace Cadence.Core.Tests;

public class SprintListTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 23);

    private static (DataPayload Data, Project Project, Sprint Sprint) Sample()
    {
        var data = new DataPayload();
        var project = new Project { Name = "Lighthouse" };
        ProjectList.Add(data, project);
        var sprint = SprintList.Draft(data, project.Id, Today);
        data.Sprints.Add(sprint);
        DataRules.StartSprint(data, sprint);
        return (data, project, sprint);
    }

    private static TaskItem Add(DataPayload data, Sprint sprint, TaskItemStatus status, string title) =>
        SprintList.AddTask(data, sprint, status, title, Now)!;

    private static string Titles(DataPayload data, Sprint sprint, TaskItemStatus status) =>
        string.Concat(SprintList.Column(data, sprint, status).Select(t => t.Title));

    [Fact]
    public void Draft_follows_the_sprints_that_are_not_finished()
    {
        var (data, project, sprint) = Sample();
        Assert.Equal(("Sprint 1", Today, Today.AddDays(13)), (sprint.Name, sprint.Start, sprint.End));

        var next = SprintList.Draft(data, project.Id, Today);
        Assert.Equal(("Sprint 2", Today.AddDays(14)), (next.Name, next.Start));

        next.Name = "sprint 3"; // the number that would come next is taken
        data.Sprints.Add(next);
        Assert.Equal("Sprint 4", SprintList.Draft(data, project.Id, Today).Name);

        SprintList.Delete(data, next, Now);
        SprintList.Complete(data, sprint, null, Now);
        Assert.Equal(Today, SprintList.Draft(data, project.Id, Today).Start);
    }

    [Fact]
    public void Draft_takes_the_length_that_all_sprints_share()
    {
        var (data, project, sprint) = Sample();
        sprint.End = sprint.Start.AddDays(6); // one week
        SprintList.Complete(data, sprint, null, Now);
        data.Sprints.Add(new Sprint { ProjectId = project.Id, Name = "Sprint 2", Start = Today.AddDays(7), End = Today.AddDays(13) });
        data.Sprints.Add(new Sprint { ProjectId = Guid.NewGuid(), Name = "Another project's", Start = Today, End = Today.AddDays(20) });

        var next = SprintList.Draft(data, project.Id, Today);
        Assert.Equal((Today.AddDays(14), Today.AddDays(20)), (next.Start, next.End));

        next.End = next.End.AddDays(1); // now they differ
        data.Sprints.Add(next);
        var last = SprintList.Draft(data, project.Id, Today);
        Assert.Equal((Today.AddDays(22), Today.AddDays(35)), (last.Start, last.End));
    }

    [Fact]
    public void Sprints_are_listed_active_planned_completed()
    {
        var (data, project, active) = Sample();
        Sprint S(string name, int start, SprintState state, int done = 0) => new()
        {
            ProjectId = project.Id, Name = name, Start = Today.AddDays(start), End = Today.AddDays(start), State = state,
            CompletedAt = state == SprintState.Completed ? Now.AddDays(done) : null,
        };
        data.Sprints.InsertRange(0, [S("old", -30, SprintState.Completed, -20), S("late", 40, SprintState.Planned), S("recent", -15, SprintState.Completed, -1), S("soon", 20, SprintState.Planned)]);
        Assert.Equal([active.Name, "soon", "late", "recent", "old"], SprintList.Sprints(data, project.Id).Select(s => s.Name));
        Assert.Equal("soon", SprintList.NextPlanned(data, project.Id)!.Name);
        Assert.Equal(active, SprintList.Active(data, project.Id));
    }

    [Fact]
    public void Cards_move_within_and_between_columns()
    {
        var (data, _, sprint) = Sample();
        var c = Add(data, sprint, TaskItemStatus.ToDo, "c");
        var b = Add(data, sprint, TaskItemStatus.ToDo, "b");
        var a = Add(data, sprint, TaskItemStatus.ToDo, "a"); // new cards go on top
        Assert.Equal("abc", Titles(data, sprint, TaskItemStatus.ToDo));

        SprintList.Move(data, sprint, a, TaskItemStatus.ToDo, c.Id, Now);
        Assert.Equal("bac", Titles(data, sprint, TaskItemStatus.ToDo));
        SprintList.Move(data, sprint, b, TaskItemStatus.ToDo, null, Now);
        Assert.Equal("acb", Titles(data, sprint, TaskItemStatus.ToDo));
        SprintList.Move(data, sprint, c, TaskItemStatus.ToDo, c.Id, Now);
        Assert.Equal("acb", Titles(data, sprint, TaskItemStatus.ToDo));

        SprintList.Move(data, sprint, a, TaskItemStatus.Done, null, Now);
        SprintList.Move(data, sprint, c, TaskItemStatus.Done, a.Id, Now);
        Assert.Equal("ca", Titles(data, sprint, TaskItemStatus.Done));
        Assert.Equal("b", Titles(data, sprint, TaskItemStatus.ToDo));
        Assert.Equal(Now, a.CompletedAt);
        Assert.Null(SprintList.AddTask(data, sprint, TaskItemStatus.ToDo, "  ", Now));
        Assert.Empty(DataRules.Validate(data));
    }

    [Fact]
    public void Completing_moves_open_tasks_and_keeps_done_ones()
    {
        var (data, project, sprint) = Sample();
        var open = Add(data, sprint, TaskItemStatus.InProgress, "open");
        var done = Add(data, sprint, TaskItemStatus.Done, "done");
        Assert.Throws<InvalidOperationException>(() => SprintList.Complete(data, sprint, sprint, Now));
        var next = SprintList.Draft(data, project.Id, Today);
        data.Sprints.Add(next);

        SprintList.Complete(data, sprint, next, Now);
        Assert.Equal((next.Id, TaskItemStatus.InProgress), (open.SprintId!.Value, open.Status));
        Assert.Equal(sprint.Id, done.SprintId);
        Assert.Equal((SprintState.Completed, Now), (sprint.State, sprint.CompletedAt!.Value));
        Assert.Throws<InvalidOperationException>(() => SprintList.Complete(data, sprint, null, Now));

        DataRules.StartSprint(data, next);
        SprintList.Complete(data, next, null, Now);
        Assert.Equal([open], ProjectList.Backlog(data, project.Id));

        // A finished task that is opened again must not disappear inside its completed sprint.
        ProjectList.SetStatus(data, done, TaskItemStatus.ToDo, Now);
        Assert.Contains(done, ProjectList.Backlog(data, project.Id));
    }

    [Fact]
    public void Adding_an_epic_takes_its_open_tasks_that_are_in_no_sprint()
    {
        var (data, project, sprint) = Sample();
        var epic = new Epic { ProjectId = project.Id };
        ProjectList.Add(data, epic);
        var free = ProjectList.AddTask(data, project, epic, "free", Now)!;
        ProjectList.SetStatus(data, ProjectList.AddTask(data, project, epic, "done", Now)!, TaskItemStatus.Done, Now);
        DataRules.SetEpic(Add(data, sprint, TaskItemStatus.ToDo, "planned"), epic, Now);
        ProjectList.AddTask(data, project, null, "other", Now);
        Assert.Equal([free], SprintList.OpenTasks(data, epic));
    }

    [Fact]
    public void Deleting_a_sprint_keeps_its_tasks()
    {
        var (data, project, sprint) = Sample();
        var task = Add(data, sprint, TaskItemStatus.ToDo, "a");
        SprintList.Delete(data, sprint, Now);
        Assert.Empty(data.Sprints);
        Assert.Equal([task], ProjectList.Backlog(data, project.Id));
    }
}
