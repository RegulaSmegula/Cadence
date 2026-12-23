namespace Cadence.Core.Model;

/// <summary>Sprints and the board: ordering, create, complete, delete, and moving cards.</summary>
public static class SprintList
{
    /// <summary>Active first, then planned by start day, then completed with the latest first.</summary>
    public static List<Sprint> Sprints(DataPayload data, Guid projectId)
    {
        var all = data.Sprints.Where(s => s.ProjectId == projectId).ToList();
        return
        [
            .. all.Where(s => s.State == SprintState.Active),
            .. all.Where(s => s.State == SprintState.Planned).OrderBy(s => s.Start).ThenBy(s => s.Id),
            .. all.Where(s => s.State == SprintState.Completed).OrderByDescending(s => s.CompletedAt),
        ];
    }

    public static Sprint? Active(DataPayload data, Guid projectId) =>
        data.Sprints.Find(s => s.ProjectId == projectId && s.State == SprintState.Active);

    /// <summary>The planned sprint that starts first.</summary>
    public static Sprint? NextPlanned(DataPayload data, Guid projectId) =>
        Sprints(data, projectId).Find(s => s.State == SprintState.Planned);

    /// <summary>A planned sprint to fill in (not added yet): the next free "Sprint N", after the sprints that aren't finished.
    /// As long as the project's other sprints if those all have the same length, otherwise two weeks.</summary>
    public static Sprint Draft(DataPayload data, Guid projectId, DateOnly today)
    {
        var sprints = Sprints(data, projectId);
        var number = sprints.Count + 1;
        while (sprints.Exists(s => s.Name.Equals($"Sprint {number}", StringComparison.OrdinalIgnoreCase))) number++;
        var start = sprints.Where(s => s.State != SprintState.Completed).Select(s => s.End.AddDays(1)).Append(today).Max();
        var lengths = sprints.Select(s => s.End.DayNumber - s.Start.DayNumber).Distinct().ToList();
        return new Sprint { ProjectId = projectId, Name = $"Sprint {number}", Start = start, End = start.AddDays(lengths is [>= 0 and var same] ? same : 13) };
    }

    /// <summary>The open tasks of an epic that adding it to a sprint brings along: not those that are planned in a sprint already.</summary>
    public static List<TaskItem> OpenTasks(DataPayload data, Epic epic) =>
        [.. ProjectList.Backlog(data, epic.ProjectId).Where(t => t.EpicId == epic.Id && t.Status != TaskItemStatus.Done)];

    /// <summary>Removes a sprint; its tasks go back to the backlog.</summary>
    public static void Delete(DataPayload data, Sprint sprint, DateTimeOffset now)
    {
        foreach (var task in data.Tasks.Where(t => t.SprintId == sprint.Id)) DataRules.SetSprint(task, null, now);
        data.Sprints.Remove(sprint);
    }

    /// <summary>Finishes the active sprint. Its open tasks move to <paramref name="next"/> (null: the backlog); done tasks stay in it.</summary>
    public static void Complete(DataPayload data, Sprint sprint, Sprint? next, DateTimeOffset now)
    {
        if (sprint.State != SprintState.Active) throw new InvalidOperationException("only the active sprint can be completed");
        if (next is not null && (next.State != SprintState.Planned || next.ProjectId != sprint.ProjectId))
            throw new InvalidOperationException("open tasks can only move to a planned sprint of the same project");
        foreach (var task in data.Tasks.Where(t => t.SprintId == sprint.Id && t.Status != TaskItemStatus.Done)) DataRules.SetSprint(task, next, now);
        sprint.State = SprintState.Completed;
        sprint.CompletedAt = now;
    }

    // ---------------------------------------------------------------- board

    /// <summary>The cards of one column, top to bottom.</summary>
    public static List<TaskItem> Column(DataPayload data, Sprint sprint, TaskItemStatus status) =>
        [.. data.Tasks.Where(t => t.SprintId == sprint.Id && t.Status == status).OrderBy(t => t.SortOrder)];

    /// <summary>Puts a card in a column, above <paramref name="before"/> (null, or a card that isn't there: at the bottom).</summary>
    public static void Move(DataPayload data, Sprint sprint, TaskItem task, TaskItemStatus status, Guid? before, DateTimeOffset now)
    {
        if (task.SprintId != sprint.Id) throw new InvalidOperationException("the task isn't in this sprint");
        if (before == task.Id && task.Status == status) return; // dropped where it was
        var column = Column(data, sprint, status);
        column.Remove(task);
        var index = column.FindIndex(t => t.Id == before);
        column.Insert(index < 0 ? column.Count : index, task);
        for (var i = 0; i < column.Count; i++) column[i].SortOrder = i;
        ProjectList.SetStatus(data, task, status, now);
    }

    /// <summary>Adds a new task at the top of a column. Null when the title is blank.</summary>
    public static TaskItem? AddTask(DataPayload data, Sprint sprint, TaskItemStatus status, string title, DateTimeOffset now)
    {
        if (data.Projects.Find(p => p.Id == sprint.ProjectId) is not { } project) return null;
        if (ProjectList.AddTask(data, project, null, title, now) is not { } task) return null;
        DataRules.SetSprint(task, sprint, now);
        Move(data, sprint, task, status, Column(data, sprint, status).Find(t => t != task)?.Id, now);
        return task;
    }
}
