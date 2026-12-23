using System.Globalization;

namespace Cadence.Core.Model;

/// <summary>Totals over a set of project tasks: computed, never stored.</summary>
public readonly record struct TaskTotals(int Total, int Done, double SpentHours, double EstimateHours)
{
    public int Open => Total - Done;
    /// <summary>0..1.</summary>
    public double Progress => Total == 0 ? 0 : (double)Done / Total;
    /// <summary><c>42h / 60h</c>.</summary>
    public string TimeText => $"{ProjectList.FormatHours(SpentHours)} / {ProjectList.FormatHours(EstimateHours)}";
}

/// <summary>Projects, their epics and their tasks: ordering, create, delete, status and totals.</summary>
public static class ProjectList
{
    // ---------------------------------------------------------------- projects

    /// <summary>The projects on a tab, in card order.</summary>
    public static List<Project> InStatus(DataPayload data, ProjectStatus status) =>
        [.. data.Projects.Where(p => p.Status == status).OrderBy(p => p.SortOrder)];

    /// <summary>Adds a project at the end of its status tab.</summary>
    public static void Add(DataPayload data, Project project)
    {
        project.SortOrder = Next(InStatus(data, project.Status).Select(p => p.SortOrder));
        data.Projects.Add(project);
    }

    /// <summary>Moves a project to another tab, at the end.</summary>
    public static void SetStatus(DataPayload data, Project project, ProjectStatus status)
    {
        if (project.Status == status) return;
        project.SortOrder = Next(InStatus(data, status).Select(p => p.SortOrder));
        project.Status = status;
    }

    /// <summary>Removes a project with its epics, sprints, tasks and documents (and the timer, if it runs on one of them).</summary>
    public static void Delete(DataPayload data, Project project)
    {
        foreach (var task in Tasks(data, project.Id)) Delete(data, task);
        data.Epics.RemoveAll(e => e.ProjectId == project.Id);
        data.Sprints.RemoveAll(s => s.ProjectId == project.Id);
        data.Documents.RemoveAll(d => d.ProjectId == project.Id);
        data.Projects.Remove(project);
    }

    // ---------------------------------------------------------------- epics

    public static List<Epic> Epics(DataPayload data, Guid projectId) =>
        [.. data.Epics.Where(e => e.ProjectId == projectId).OrderBy(e => e.SortOrder)];

    public static void Add(DataPayload data, Epic epic)
    {
        epic.SortOrder = Next(Epics(data, epic.ProjectId).Select(e => e.SortOrder));
        data.Epics.Add(epic);
    }

    /// <summary>Moves an epic to just above <paramref name="before"/>, or to the end.</summary>
    public static void Move(DataPayload data, Epic epic, Guid? before)
    {
        if (epic.Id == before) return;
        var epics = Epics(data, epic.ProjectId);
        epics.Remove(epic);
        var at = epics.FindIndex(e => e.Id == before);
        epics.Insert(at < 0 ? epics.Count : at, epic);
        for (var i = 0; i < epics.Count; i++) epics[i].SortOrder = i;
    }

    /// <summary>Removes an epic; its tasks and linked documents stay in the project without an epic.</summary>
    public static void Delete(DataPayload data, Epic epic, DateTimeOffset now)
    {
        foreach (var task in data.Tasks.Where(t => t.EpicId == epic.Id)) DataRules.SetEpic(task, null, now);
        DocumentList.Unlink(data, epic.Id);
        data.Epics.Remove(epic);
    }

    // ---------------------------------------------------------------- tasks

    public static List<TaskItem> Tasks(DataPayload data, Guid projectId) =>
        [.. data.Tasks.Where(t => t.ProjectId == projectId)];

    /// <summary>All tasks of an epic, in any sprint or none: open ones first, each in manual order.</summary>
    public static List<TaskItem> InEpic(DataPayload data, Guid epicId) =>
        [.. data.Tasks.Where(t => t.EpicId == epicId).OrderBy(t => t.Status == TaskItemStatus.Done).ThenBy(t => t.SortOrder)];

    /// <summary>
    /// Tasks that are in no sprint: open ones first, each in manual order. An open task in a completed sprint (it was
    /// done and got opened again) counts too, or it would show up nowhere.
    /// </summary>
    public static List<TaskItem> Backlog(DataPayload data, Guid projectId)
    {
        var completed = data.Sprints.Where(s => s.ProjectId == projectId && s.State == SprintState.Completed).Select(s => s.Id).ToHashSet();
        return [.. data.Tasks.Where(t => t.ProjectId == projectId
                && (t.SprintId is not { } sprint || (t.Status != TaskItemStatus.Done && completed.Contains(sprint))))
            .OrderBy(t => t.Status == TaskItemStatus.Done).ThenBy(t => t.SortOrder)];
    }

    /// <summary>The SortOrder that puts a task after all others of the project.</summary>
    public static double NextTaskOrder(DataPayload data, Guid projectId) => Next(Tasks(data, projectId).Select(t => t.SortOrder));

    /// <summary>Adds a task to the project's backlog. Null when the title is blank.</summary>
    public static TaskItem? AddTask(DataPayload data, Project project, Epic? epic, string title, DateTimeOffset now)
    {
        title = title.Trim();
        if (title.Length == 0) return null;
        var task = NewTask(data, project, now);
        task.Title = title;
        DataRules.SetEpic(task, epic, now);
        data.Tasks.Add(task);
        return task;
    }

    /// <summary>A task for the project's backlog that isn't in the data yet, and has no title.</summary>
    public static TaskItem NewTask(DataPayload data, Project project, DateTimeOffset now) => new()
    {
        Kind = TaskKind.Project,
        ProjectId = project.Id,
        Status = TaskItemStatus.Backlog,
        SortOrder = NextTaskOrder(data, project.Id),
        CreatedAt = now,
        UpdatedAt = now,
    };

    /// <summary>Sets a project task's status; CompletedAt follows Done. Finishing a task stops its timer.</summary>
    public static void SetStatus(DataPayload data, TaskItem task, TaskItemStatus status, DateTimeOffset now)
    {
        if (task.Kind != TaskKind.Project) throw new InvalidOperationException("not a project task");
        if (task.Status == status) return;
        task.Status = status;
        task.CompletedAt = status == TaskItemStatus.Done ? now : null;
        task.UpdatedAt = now;
        if (status == TaskItemStatus.Done && data.Timer?.TaskId == task.Id) TaskTimer.Stop(data, now, SessionEndReason.Manual);
    }

    /// <summary>Removes a project task, and the timer if it runs on it. Documents linked to it stay in the project.</summary>
    public static void Delete(DataPayload data, TaskItem task)
    {
        if (data.Timer?.TaskId == task.Id) data.Timer = null;
        DocumentList.Unlink(data, task.Id);
        data.Tasks.Remove(task);
    }

    // ---------------------------------------------------------------- time and totals

    /// <summary>
    /// Sessions plus the manual adjustment. Not the running time: that is shown live next to it and counts
    /// once the timer stops.
    /// </summary>
    public static double SpentHours(TaskItem task) => (SessionMinutes(task) + task.ManualAdjustmentMinutes) / 60;

    /// <summary>An edited total becomes a manual adjustment, so the session log stays truthful.</summary>
    public static void SetSpentHours(TaskItem task, double hours, DateTimeOffset now)
    {
        if (task.Kind != TaskKind.Project) throw new InvalidOperationException("only project tasks have time tracking");
        task.ManualAdjustmentMinutes = (int)Math.Round(Math.Max(0, hours) * 60 - SessionMinutes(task));
        task.UpdatedAt = now;
    }

    private static double SessionMinutes(TaskItem task) => task.Sessions.Sum(s => (s.End - s.Start).TotalMinutes);

    public static TaskTotals Totals(IEnumerable<TaskItem> tasks)
    {
        int total = 0, done = 0;
        double spent = 0, estimate = 0;
        foreach (var t in tasks)
        {
            total++;
            if (t.Status == TaskItemStatus.Done) done++;
            spent += SpentHours(t);
            estimate += t.EstimateHours ?? 0;
        }
        return new TaskTotals(total, done, spent, estimate);
    }

    /// <summary>A task's <c>1.5h / 3h</c> (spent / estimate), <c>1.5h</c> without an estimate, or nothing.</summary>
    public static string TimeText(TaskItem task)
    {
        var spent = SpentHours(task);
        return task.EstimateHours is { } e ? $"{FormatHours(spent)} / {FormatHours(e)}" : spent > 0 ? FormatHours(spent) : "";
    }

    /// <summary><c>1.5h</c>, <c>42h</c>.</summary>
    public static string FormatHours(double hours) => hours.ToString("0.#", CultureInfo.InvariantCulture) + "h";

    /// <summary><c>31 Aug – 21 Jan</c>; one side, both or none may be set.</summary>
    public static string FormatDates(DateOnly? start, DateOnly? end)
    {
        var c = CultureInfo.InvariantCulture;
        return (start, end) switch
        {
            ({ } s, { } e) => $"{s.ToString("d MMM", c)} – {e.ToString("d MMM", c)}",
            ({ } s, null) => $"From {s.ToString("d MMM", c)}",
            (null, { } e) => $"Until {e.ToString("d MMM", c)}",
            _ => "",
        };
    }

    /// <summary>All tags in use, for autocomplete.</summary>
    public static List<string> Tags(DataPayload data) =>
        [.. data.Tasks.SelectMany(t => t.Tags).Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase)];

    private static double Next(IEnumerable<double> orders) => orders.DefaultIfEmpty(-1).Max() + 1;
}
