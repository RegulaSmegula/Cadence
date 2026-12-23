namespace Cadence.Core.Model;

/// <summary>
/// The model's invariants: <see cref="Validate"/> reports violations in a loaded payload,
/// and the operations below change tasks/sprints without breaking them (they throw instead).
/// </summary>
public static class DataRules
{
    /// <summary>Human-readable violations; empty when the payload is consistent.</summary>
    public static List<string> Validate(DataPayload data)
    {
        var errors = new List<string>();
        var tasks = data.Tasks.ToDictionary(t => t.Id);
        var projects = data.Projects.Select(p => p.Id).ToHashSet();
        var epics = data.Epics.ToDictionary(e => e.Id);
        var sprints = data.Sprints.ToDictionary(s => s.Id);

        foreach (var t in data.Tasks)
        {
            var name = $"task {t.Id} '{t.Title}'";
            switch (t.Kind)
            {
                case TaskKind.Group:
                    if (t.ParentId is not null) errors.Add($"{name}: groups can't be nested");
                    if (t.ProjectId is not null || t.EpicId is not null || t.SprintId is not null) errors.Add($"{name}: a group can't belong to a project");
                    if (t.CompletedAt is not null) errors.Add($"{name}: a group has no completion of its own");
                    if (HasTime(t)) errors.Add($"{name}: a group has no time tracking");
                    break;
                case TaskKind.Quick:
                    if (t.ProjectId is not null || t.EpicId is not null || t.SprintId is not null) errors.Add($"{name}: a quick item can't belong to a project");
                    if (HasTime(t)) errors.Add($"{name}: quick items have no time tracking");
                    if (t.ParentId is { } parentId && (!tasks.TryGetValue(parentId, out var parent) || parent.Kind != TaskKind.Group))
                        errors.Add($"{name}: parent {parentId} is not a group");
                    break;
                case TaskKind.Project:
                    if (t.ParentId is not null) errors.Add($"{name}: a project task can't be inside a group");
                    if (t.ProjectId is not { } projectId || !projects.Contains(projectId)) { errors.Add($"{name}: unknown project"); break; }
                    if (t.EpicId is { } epicId && (!epics.TryGetValue(epicId, out var epic) || epic.ProjectId != projectId))
                        errors.Add($"{name}: epic {epicId} is not in its project");
                    if (t.SprintId is { } sprintId && (!sprints.TryGetValue(sprintId, out var sprint) || sprint.ProjectId != projectId))
                        errors.Add($"{name}: sprint {sprintId} is not in its project");
                    break;
            }
        }

        foreach (var e in data.Epics.Where(e => !projects.Contains(e.ProjectId))) errors.Add($"epic {e.Id} '{e.Name}': unknown project");
        foreach (var s in data.Sprints.Where(s => !projects.Contains(s.ProjectId))) errors.Add($"sprint {s.Id} '{s.Name}': unknown project");
        foreach (var g in data.Sprints.Where(s => s.State == SprintState.Active).GroupBy(s => s.ProjectId).Where(g => g.Count() > 1))
            errors.Add($"project {g.Key}: {g.Count()} active sprints");

        foreach (var d in data.Documents)
        {
            var name = $"document {d.Id} '{d.Title}'";
            if (!projects.Contains(d.ProjectId)) errors.Add($"{name}: unknown project");
            if (d.EpicId is not null && d.TaskId is not null) errors.Add($"{name}: linked to an epic and a task");
            if (d.EpicId is { } epicId && (!epics.TryGetValue(epicId, out var epic) || epic.ProjectId != d.ProjectId))
                errors.Add($"{name}: epic {epicId} is not in its project");
            if (d.TaskId is { } taskId && (!tasks.TryGetValue(taskId, out var task) || task.ProjectId != d.ProjectId))
                errors.Add($"{name}: task {taskId} is not in its project");
        }

        if (data.Timer is { } timer && (!tasks.TryGetValue(timer.TaskId, out var timed) || timed.Kind != TaskKind.Project))
            errors.Add($"timer: task {timer.TaskId} is not a project task");
        return errors;
    }

    private static bool HasTime(TaskItem t) => t.Sessions.Count > 0 || t.ManualAdjustmentMinutes != 0 || t.EstimateHours is not null;

    /// <summary>All children are checked (and there is at least one). Derived, never stored.</summary>
    public static bool IsGroupComplete(DataPayload data, TaskItem group)
    {
        var any = false;
        foreach (var t in data.Tasks)
        {
            if (t.ParentId != group.Id) continue;
            if (t.CompletedAt is null) return false;
            any = true;
        }
        return any;
    }

    /// <summary>Turns a top-level quick item into a group (toggle list).</summary>
    public static void MakeGroup(TaskItem item, DateTimeOffset now)
    {
        Require(item.Kind == TaskKind.Quick && item.ParentId is null, "only a top-level quick item can become a group");
        item.Kind = TaskKind.Group;
        item.CompletedAt = null;
        item.UpdatedAt = now;
    }

    /// <summary>Puts a quick item into a group, or takes it out (group null). Groups never nest.</summary>
    public static void SetGroup(TaskItem item, TaskItem? group, DateTimeOffset now)
    {
        Require(item.Kind == TaskKind.Quick, "only quick items can be in a group");
        Require(group is null || group.Kind == TaskKind.Group, "the target is not a group");
        item.ParentId = group?.Id;
        item.UpdatedAt = now;
    }

    /// <summary>Quick → project task: Kind=Project, Status=ToDo, out of its group, keeps its scheduled day.</summary>
    public static void ConvertToProjectTask(TaskItem item, Project project, DateTimeOffset now)
    {
        Require(item.Kind == TaskKind.Quick, "only quick items can be moved to a project");
        item.Kind = TaskKind.Project;
        item.ProjectId = project.Id;
        item.EpicId = null;
        item.SprintId = null;
        item.ParentId = null;
        item.Status = TaskItemStatus.ToDo;
        item.CompletedAt = null;
        item.StartTime = null;
        item.UpdatedAt = now;
    }

    /// <summary>
    /// Moves a project task to another project; its epic and sprint are cleared. Documents linked to it stay in their
    /// project, without the link.
    /// </summary>
    public static void SetProject(DataPayload data, TaskItem task, Project project, DateTimeOffset now)
    {
        Require(task.Kind == TaskKind.Project, "not a project task");
        if (task.ProjectId == project.Id) return;
        task.ProjectId = project.Id;
        task.EpicId = null;
        task.SprintId = null;
        task.UpdatedAt = now;
        DocumentList.Unlink(data, task.Id);
    }

    public static void SetEpic(TaskItem task, Epic? epic, DateTimeOffset now)
    {
        Require(task.Kind == TaskKind.Project, "not a project task");
        Require(epic is null || epic.ProjectId == task.ProjectId, "the epic belongs to another project");
        task.EpicId = epic?.Id;
        task.UpdatedAt = now;
    }

    public static void SetSprint(TaskItem task, Sprint? sprint, DateTimeOffset now)
    {
        Require(task.Kind == TaskKind.Project, "not a project task");
        Require(sprint is null || sprint.ProjectId == task.ProjectId, "the sprint belongs to another project");
        task.SprintId = sprint?.Id;
        task.UpdatedAt = now;
    }

    /// <summary>Activates a planned sprint. Only one sprint per project can be active.</summary>
    public static void StartSprint(DataPayload data, Sprint sprint)
    {
        Require(sprint.State == SprintState.Planned, "only a planned sprint can be started");
        Require(!data.Sprints.Any(s => s.ProjectId == sprint.ProjectId && s.State == SprintState.Active),
            "the project already has an active sprint");
        sprint.State = SprintState.Active;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
