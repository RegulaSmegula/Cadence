using Cadence.Core.Model;

namespace Cadence.Core.Tests;

public class DataRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private static (DataPayload data, Project p, Epic e, Sprint s) ProjectFixture()
    {
        var p = new Project { Name = "Lighthouse" };
        var e = new Epic { ProjectId = p.Id, Name = "Report" };
        var s = new Sprint { ProjectId = p.Id, Name = "Sprint 1" };
        return (new DataPayload { Projects = [p], Epics = [e], Sprints = [s] }, p, e, s);
    }

    [Fact]
    public void Consistent_payload_has_no_violations()
    {
        var (data, p, e, s) = ProjectFixture();
        var group = new TaskItem { Kind = TaskKind.Group, Title = "Playtest night" };
        data.Tasks.AddRange([
            group,
            new TaskItem { Kind = TaskKind.Quick, ParentId = group.Id, Title = "child" },
            new TaskItem { Kind = TaskKind.Project, ProjectId = p.Id, EpicId = e.Id, SprintId = s.Id, Title = "Write intro" },
        ]);
        Assert.Empty(DataRules.Validate(data));
    }

    [Fact]
    public void Violations_are_reported()
    {
        var (data, p, _, _) = ProjectFixture();
        var (_, other, otherEpic, otherSprint) = ProjectFixture();
        data.Projects.Add(other);
        data.Epics.Add(otherEpic);
        data.Sprints.Add(otherSprint);
        var group = new TaskItem { Kind = TaskKind.Group, Title = "g", CompletedAt = Now };
        var nested = new TaskItem { Kind = TaskKind.Group, Title = "nested", ParentId = group.Id };
        var quickInQuick = new TaskItem { Kind = TaskKind.Quick, Title = "q" };
        var child = new TaskItem { Kind = TaskKind.Quick, Title = "c", ParentId = quickInQuick.Id };
        var wrongEpic = new TaskItem { Kind = TaskKind.Project, ProjectId = p.Id, EpicId = otherEpic.Id, Title = "we" };
        var wrongSprint = new TaskItem { Kind = TaskKind.Project, ProjectId = p.Id, SprintId = otherSprint.Id, Title = "ws" };
        var timedQuick = new TaskItem { Kind = TaskKind.Quick, Title = "tq", Sessions = [new TimeSession()] };
        data.Tasks.AddRange([group, nested, quickInQuick, child, wrongEpic, wrongSprint, timedQuick]);
        data.Sprints.Add(new Sprint { ProjectId = p.Id, State = SprintState.Active });
        data.Sprints.Add(new Sprint { ProjectId = p.Id, State = SprintState.Active });
        data.Timer = new ActiveTimer { TaskId = quickInQuick.Id };

        var errors = DataRules.Validate(data);
        Assert.Contains(errors, m => m.Contains("'g'") && m.Contains("no completion"));
        Assert.Contains(errors, m => m.Contains("'nested'") && m.Contains("nested"));
        Assert.Contains(errors, m => m.Contains("'c'") && m.Contains("not a group"));
        Assert.Contains(errors, m => m.Contains("'we'") && m.Contains("epic"));
        Assert.Contains(errors, m => m.Contains("'ws'") && m.Contains("sprint"));
        Assert.Contains(errors, m => m.Contains("'tq'") && m.Contains("time tracking"));
        Assert.Contains(errors, m => m.Contains("2 active sprints"));
        Assert.Contains(errors, m => m.StartsWith("timer:"));
    }

    [Fact]
    public void Group_completion_is_derived_from_children()
    {
        var data = new DataPayload();
        var group = new TaskItem { Kind = TaskKind.Group };
        data.Tasks.Add(group);
        Assert.False(DataRules.IsGroupComplete(data, group)); // empty group isn't complete

        var a = new TaskItem { ParentId = group.Id, CompletedAt = Now };
        var b = new TaskItem { ParentId = group.Id };
        data.Tasks.AddRange([a, b]);
        Assert.False(DataRules.IsGroupComplete(data, group));
        b.CompletedAt = Now;
        Assert.True(DataRules.IsGroupComplete(data, group));
        data.Tasks.Add(new TaskItem { ParentId = group.Id }); // adding an unchecked child un-completes it
        Assert.False(DataRules.IsGroupComplete(data, group));
    }

    [Fact]
    public void Groups_hold_only_quick_items_and_never_nest()
    {
        var group = new TaskItem { Kind = TaskKind.Group };
        var other = new TaskItem { Kind = TaskKind.Group };
        var item = new TaskItem { Kind = TaskKind.Quick };

        DataRules.SetGroup(item, group, Now);
        Assert.Equal(group.Id, item.ParentId);
        Assert.Throws<InvalidOperationException>(() => DataRules.SetGroup(other, group, Now));
        Assert.Throws<InvalidOperationException>(() => DataRules.SetGroup(new TaskItem(), item, Now));
        Assert.Throws<InvalidOperationException>(() => DataRules.MakeGroup(item, Now)); // a child can't become a group
        DataRules.SetGroup(item, null, Now);
        Assert.Null(item.ParentId);

        item.CompletedAt = Now;
        DataRules.MakeGroup(item, Now);
        Assert.Equal(TaskKind.Group, item.Kind);
        Assert.Null(item.CompletedAt);
    }

    [Fact]
    public void Quick_item_converts_to_a_project_task()
    {
        var (_, p, _, _) = ProjectFixture();
        var day = new DateOnly(2026, 12, 22);
        var item = new TaskItem
        {
            Kind = TaskKind.Quick, ParentId = Guid.NewGuid(), ScheduledDate = day,
            StartTime = new TimeOnly(10, 0), CompletedAt = Now,
        };
        DataRules.ConvertToProjectTask(item, p, Now);
        Assert.Equal(TaskKind.Project, item.Kind);
        Assert.Equal(p.Id, item.ProjectId);
        Assert.Equal(TaskItemStatus.ToDo, item.Status);
        Assert.Null(item.ParentId);
        Assert.Null(item.CompletedAt);
        Assert.Null(item.StartTime);
        Assert.Equal(day, item.ScheduledDate);
        Assert.Throws<InvalidOperationException>(() => DataRules.ConvertToProjectTask(item, p, Now));
    }

    [Fact]
    public void Epic_and_sprint_must_belong_to_the_tasks_project()
    {
        var (_, p, e, s) = ProjectFixture();
        var (_, other, otherEpic, otherSprint) = ProjectFixture();
        var task = new TaskItem { Kind = TaskKind.Project, ProjectId = p.Id };

        DataRules.SetEpic(task, e, Now);
        DataRules.SetSprint(task, s, Now);
        Assert.Throws<InvalidOperationException>(() => DataRules.SetEpic(task, otherEpic, Now));
        Assert.Throws<InvalidOperationException>(() => DataRules.SetSprint(task, otherSprint, Now));

        DataRules.SetProject(new DataPayload(), task, other, Now); // changing project clears epic and sprint
        Assert.Equal(other.Id, task.ProjectId);
        Assert.Null(task.EpicId);
        Assert.Null(task.SprintId);
    }

    [Fact]
    public void Only_one_active_sprint_per_project()
    {
        var (data, p, _, first) = ProjectFixture();
        var second = new Sprint { ProjectId = p.Id };
        var elsewhere = new Sprint { ProjectId = Guid.NewGuid() };
        data.Sprints.AddRange([second, elsewhere]);

        DataRules.StartSprint(data, first);
        Assert.Equal(SprintState.Active, first.State);
        Assert.Throws<InvalidOperationException>(() => DataRules.StartSprint(data, second));
        DataRules.StartSprint(data, elsewhere); // other projects are independent
        Assert.Throws<InvalidOperationException>(() => DataRules.StartSprint(data, first)); // not planned any more
    }
}
