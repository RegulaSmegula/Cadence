using System.Text.Json;
using System.Text.Json.Nodes;
using Cadence.Core.Model;

namespace Cadence.Core.Tests;

public class UndoHistoryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Day = new(2026, 12, 22);

    private readonly DataPayload _data = new();
    private readonly UndoHistory _history = new();
    private readonly Project _project = new() { Name = "Lighthouse" };

    public UndoHistoryTests()
    {
        ProjectList.Add(_data, _project);
        _history.Reset(_data);
    }

    private TaskItem Task(string title) => _data.Tasks.Single(t => t.Title == title);

    private void Do(Action change, bool isStep = true, string? key = null, DateTimeOffset? at = null)
    {
        change();
        _history.Record(_data, at ?? Now, isStep, key);
    }

    private bool Undo() => _history.Undo(_data, Now, out _);
    private bool Redo() => _history.Redo(_data, Now);

    private TaskItem AddTask(string title)
    {
        Do(() => ProjectList.AddTask(_data, _project, null, title, Now));
        return Task(title);
    }

    private void StartTimer(string title, DateTimeOffset at) =>
        Do(() => TaskTimer.Start(_data, Task(title), Guid.Empty, "PC", at), isStep: false);

    [Fact]
    public void Create_edit_and_delete_go_back_and_forth()
    {
        AddTask("a");
        Do(() => { Task("a").DescriptionMd = "text"; Task("a").Tags.Add("tag"); });
        Do(() => ProjectList.Delete(_data, Task("a")));

        Assert.True(Undo());
        Assert.Equal("text", Task("a").DescriptionMd);
        Assert.True(Undo());
        Assert.Null(Task("a").DescriptionMd);
        Assert.Empty(Task("a").Tags);
        Assert.True(Undo());
        Assert.Empty(_data.Tasks);
        Assert.False(Undo());

        Assert.True(Redo());
        Assert.True(Redo());
        Assert.Equal(["tag"], Task("a").Tags);
        Assert.True(Redo());
        Assert.Empty(_data.Tasks);
        Assert.False(Redo());
    }

    [Fact]
    public void A_new_edit_ends_redo_but_a_change_that_is_no_step_does_not()
    {
        AddTask("a");
        Undo();
        Do(() => _data.Settings.GradientFrom = "#000000");
        Assert.True(_history.CanRedo);
        AddTask("b");
        Assert.False(_history.CanRedo);
    }

    [Fact]
    public void Saving_what_was_there_already_or_folding_a_group_is_no_step()
    {
        Do(() => QuickList.Add(_data, Day, null, "group", Now));
        Do(() => DataRules.MakeGroup(Task("group"), Now));
        Do(() => QuickList.SetCollapsed(Task("group"), true, Now));
        Do(() => Task("group").UpdatedAt = Now.AddHours(1));
        Undo();
        Assert.Equal(TaskKind.Quick, Task("group").Kind);
    }

    [Fact]
    public void Typing_in_one_field_is_one_step_until_a_pause()
    {
        AddTask("a");
        var id = Task("a").Id;
        TaskItem It() => _data.Tasks.Single(t => t.Id == id);
        Do(() => It().Title = "ab", key: "title");
        Do(() => It().Title = "abc", key: "title", at: Now.AddSeconds(2));
        Do(() => It().Title = "abcd", key: "title", at: Now.AddSeconds(20));
        Do(() => It().DescriptionMd = "x", key: "description", at: Now.AddSeconds(21));
        Undo();
        Assert.Null(It().DescriptionMd);
        Undo();
        Assert.Equal("abc", It().Title);
        Undo();
        Assert.Equal("a", It().Title);
    }

    [Fact]
    public void A_step_that_changed_nothing_in_the_end_is_skipped()
    {
        AddTask("a");
        Do(() => Task("a").Title = "ab", key: "title");
        Do(() => Task("ab").Title = "a", key: "title");
        Assert.True(Undo());
        Assert.Empty(_data.Tasks);
    }

    [Fact]
    public void Tracked_time_and_the_timer_survive_undoing_an_earlier_edit()
    {
        AddTask("a");
        Do(() => Task("a").Priority = Priority.High);
        StartTimer("a", Now);
        Do(() => TaskTimer.Stop(_data, Now.AddHours(1), SessionEndReason.Manual), isStep: false);
        StartTimer("a", Now.AddHours(2));

        Assert.True(Undo());
        Assert.Equal(Priority.None, Task("a").Priority);
        Assert.Single(Task("a").Sessions);
        Assert.Equal(Task("a").Id, _data.Timer!.TaskId);

        // Undoing its creation would throw the time away.
        Assert.False(_history.Undo(_data, Now, out var blockedBy));
        Assert.Equal("a", blockedBy);
        Assert.Single(_data.Tasks);
    }

    [Fact]
    public void Deleting_a_session_is_undone_next_to_a_newer_one()
    {
        AddTask("a");
        Do(() => TaskTimer.SetSession(Task("a"), null, Now, Now.AddHours(1), Now));
        Do(() => Task("a").Sessions.Clear());
        StartTimer("a", Now.AddHours(2));
        Do(() => TaskTimer.Stop(_data, Now.AddHours(4), SessionEndReason.Manual), isStep: false);
        Undo();
        Assert.Equal(3, ProjectList.SpentHours(Task("a")));
        Redo();
        Assert.Equal(2, ProjectList.SpentHours(Task("a")));
    }

    [Fact]
    public void Undoing_Done_keeps_the_session_that_it_ended_and_redo_stops_a_new_timer()
    {
        AddTask("a");
        StartTimer("a", Now.AddHours(-1));
        Do(() => ProjectList.SetStatus(_data, Task("a"), TaskItemStatus.Done, Now));
        Undo();
        Assert.Equal(TaskItemStatus.InProgress, Task("a").Status);
        Assert.Null(Task("a").CompletedAt);
        Assert.Null(_data.Timer);
        Assert.Single(Task("a").Sessions);

        StartTimer("a", Now.AddMinutes(-10));
        Redo();
        Assert.Equal(TaskItemStatus.Done, Task("a").Status);
        Assert.Null(_data.Timer);
        Assert.Equal(2, Task("a").Sessions.Count);
    }

    [Fact]
    public void Redoing_a_delete_with_the_timer_running_keeps_its_time_for_undo()
    {
        AddTask("a");
        Do(() => ProjectList.Delete(_data, Task("a")));
        Undo();
        StartTimer("a", Now.AddHours(-1));
        Redo();
        Assert.Null(_data.Timer);
        Undo();
        Assert.Single(Task("a").Sessions);
    }

    [Fact]
    public void Undoing_a_conversion_to_a_project_task_gives_the_quick_item_back()
    {
        Do(() => QuickList.Add(_data, Day, null, "9:30 Call", Now));
        Do(() => DataRules.ConvertToProjectTask(Task("Call"), _project, Now));
        Undo();
        Assert.Equal(TaskKind.Quick, Task("Call").Kind);
        Assert.Equal(new TimeOnly(9, 30), Task("Call").StartTime);
        Assert.Empty(DataRules.Validate(_data));
    }

    /// <summary>Many different edits on a larger dataset: undoing them all gives the data back exactly, redoing them too.</summary>
    [Fact]
    public void Undo_and_redo_everything_on_a_medium_dataset()
    {
        var data = MediumData.Create();
        var history = new UndoHistory();
        history.Reset(data);
        var random = new Random(9);
        var states = new List<string> { State(data) };
        for (var i = 0; i < 80; i++)
        {
            var tasks = data.Tasks.Where(t => t.Kind == TaskKind.Project).ToList();
            var task = tasks[random.Next(tasks.Count)];
            var project = data.Projects[random.Next(data.Projects.Count)];
            var sprint = data.Sprints.Find(s => s.ProjectId == project.Id);
            switch (random.Next(11))
            {
                case 0: ProjectList.Delete(data, task); break;
                case 1: ProjectList.SetStatus(data, task, (TaskItemStatus)random.Next(5), Now); break;
                case 2: Planner.Schedule(data, task, Day.AddDays(random.Next(7)), null, Now); break;
                case 3: ProjectList.AddTask(data, project, null, $"new {i}", Now); break;
                case 4: if (task.Sessions.Count > 0) task.Sessions.RemoveAt(0); break;
                case 5: if (random.Next(5) == 0 && data.Projects.Count > 3) ProjectList.Delete(data, project); break;
                case 6: ProjectList.SetStatus(data, project, (ProjectStatus)random.Next(3)); break;
                case 7: if (sprint is not null) SprintList.Delete(data, sprint, Now); break;
                case 8: QuickList.Add(data, Day, null, $"quick {i}", Now); break;
                case 9: if (data.Epics.Find(e => e.ProjectId == project.Id) is { } epic) ProjectList.Delete(data, epic, Now); break;
                case 10: task.Checklist.Add(new ChecklistEntry { Text = $"step {i}" }); break;
            }
            if (history.Record(data, Now)) states.Add(State(data));
        }
        Assert.True(states.Count > 50);
        for (var i = states.Count - 2; i >= 0; i--)
        {
            Assert.True(history.Undo(data, Now, out _));
            Assert.Equal(states[i], State(data));
        }
        Assert.False(history.CanUndo);
        for (var i = 1; i < states.Count; i++)
        {
            Assert.True(history.Redo(data, Now));
            Assert.Equal(states[i], State(data));
        }
        Assert.Empty(DataRules.Validate(data));
    }

    private static string State(DataPayload data)
    {
        var json = JsonSerializer.SerializeToNode(data)!;
        foreach (var task in json["Tasks"]!.AsArray())
        {
            task!.AsObject().Remove("UpdatedAt");
            // A session comes back at the end of the list; the log sorts by start.
            task["Sessions"] = new JsonArray([.. task["Sessions"]!.AsArray().OrderBy(s => (string)s!["Id"]!).Select(s => s!.DeepClone())]);
        }
        return json.ToJsonString();
    }
}
