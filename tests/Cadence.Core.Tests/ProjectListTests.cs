using Cadence.Core.Model;

namespace Cadence.Core.Tests;

public class ProjectListTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    private static (DataPayload Data, Project Project, Epic Epic) Sample()
    {
        var data = new DataPayload();
        var project = new Project { Name = "Lighthouse" };
        ProjectList.Add(data, project);
        var epic = new Epic { ProjectId = project.Id, Name = "Research" };
        ProjectList.Add(data, epic);
        return (data, project, epic);
    }

    [Fact]
    public void Projects_keep_their_order_per_tab()
    {
        var (data, a, _) = Sample();
        var b = new Project { Name = "b" };
        var c = new Project { Name = "c", Status = ProjectStatus.Done };
        ProjectList.Add(data, b);
        ProjectList.Add(data, c);
        Assert.Equal([a, b], ProjectList.InStatus(data, ProjectStatus.Active));

        ProjectList.SetStatus(data, a, ProjectStatus.Done);
        Assert.Equal([c, a], ProjectList.InStatus(data, ProjectStatus.Done));
    }

    [Fact]
    public void An_epic_has_all_its_tasks_done_ones_last()
    {
        var (data, project, epic) = Sample();
        var a = ProjectList.AddTask(data, project, epic, "a", Now)!;
        var b = ProjectList.AddTask(data, project, epic, "b", Now)!;
        ProjectList.AddTask(data, project, null, "no epic", Now);
        var c = ProjectList.AddTask(data, project, epic, "c", Now)!;
        ProjectList.SetStatus(data, a, TaskItemStatus.Done, Now);
        var sprint = new Sprint { ProjectId = project.Id };
        data.Sprints.Add(sprint);
        DataRules.SetSprint(c, sprint, Now);
        Assert.Equal([b, c, a], ProjectList.InEpic(data, epic.Id));
    }

    [Fact]
    public void Epics_move_up_down_and_to_the_end()
    {
        var (data, project, a) = Sample();
        var (b, c) = (new Epic { ProjectId = project.Id }, new Epic { ProjectId = project.Id });
        ProjectList.Add(data, b);
        ProjectList.Add(data, c);
        ProjectList.Move(data, c, a.Id);
        Assert.Equal([c, a, b], ProjectList.Epics(data, project.Id));
        ProjectList.Move(data, c, null);
        Assert.Equal([a, b, c], ProjectList.Epics(data, project.Id));
        ProjectList.Move(data, a, c.Id);
        Assert.Equal([b, a, c], ProjectList.Epics(data, project.Id));
        ProjectList.Move(data, a, a.Id); // onto itself
        Assert.Equal([b, a, c], ProjectList.Epics(data, project.Id));
    }

    [Fact]
    public void Totals_add_up_sessions_adjustments_and_estimates()
    {
        var (data, project, epic) = Sample();
        var a = ProjectList.AddTask(data, project, epic, " a ", Now)!;
        var b = ProjectList.AddTask(data, project, null, "b", Now)!;
        Assert.Equal("a", a.Title);
        Assert.Null(ProjectList.AddTask(data, project, null, "  ", Now));

        a.EstimateHours = 3;
        a.Sessions.Add(new TimeSession { Start = Now, End = Now.AddMinutes(60) });
        ProjectList.SetSpentHours(a, 1.5, Now);
        Assert.Equal(30, a.ManualAdjustmentMinutes);
        Assert.Equal(1.5, ProjectList.SpentHours(a));
        ProjectList.SetStatus(data, b, TaskItemStatus.Done, Now);
        Assert.Equal(Now, b.CompletedAt);

        var totals = ProjectList.Totals(ProjectList.Tasks(data, project.Id));
        Assert.Equal(new TaskTotals(2, 1, 1.5, 3), totals);
        Assert.Equal("1.5h / 3h", totals.TimeText);
        Assert.Equal(0.5, totals.Progress);
        Assert.Equal([a, b], ProjectList.Backlog(data, project.Id)); // done last

        ProjectList.SetStatus(data, b, TaskItemStatus.Review, Now);
        Assert.Null(b.CompletedAt);
    }

    [Fact]
    public void Deleting_an_epic_keeps_its_tasks()
    {
        var (data, project, epic) = Sample();
        var task = ProjectList.AddTask(data, project, epic, "a", Now)!;
        ProjectList.Delete(data, epic, Now);
        Assert.Null(task.EpicId);
        Assert.Contains(task, data.Tasks);
        Assert.Empty(DataRules.Validate(data));
    }

    [Fact]
    public void Deleting_a_project_removes_everything_in_it_and_nothing_else()
    {
        var (data, project, epic) = Sample();
        var task = ProjectList.AddTask(data, project, epic, "a", Now)!;
        data.Sprints.Add(new Sprint { ProjectId = project.Id });
        data.Timer = new ActiveTimer { TaskId = task.Id };
        var quick = QuickList.Add(data, new DateOnly(2026, 12, 21), null, "quick", Now)!;

        ProjectList.Delete(data, project);
        Assert.Empty(data.Projects);
        Assert.Empty(data.Epics);
        Assert.Empty(data.Sprints);
        Assert.Null(data.Timer);
        Assert.Equal([quick], data.Tasks);
        Assert.Empty(DataRules.Validate(data));
    }
}
