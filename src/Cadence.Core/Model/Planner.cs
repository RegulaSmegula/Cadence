namespace Cadence.Core.Model;

/// <summary>How close a due date is; a finished epic is always Normal.</summary>
public enum DueState { None, Normal, Soon, Overdue }

/// <summary>
/// The week planner: project tasks on days, and the due dates of epics. A day has its own order
/// (<see cref="TaskItem.DayOrder"/>), because SortOrder is the task's place on the board and in the backlog.
/// </summary>
public static class Planner
{
    /// <summary>The project tasks on a day, top to bottom.</summary>
    public static List<TaskItem> Day(DataPayload data, DateOnly day) =>
        [.. data.Tasks.Where(t => t.Kind == TaskKind.Project && t.ScheduledDate == day).OrderBy(t => t.DayOrder).ThenBy(t => t.Id)];

    /// <summary>
    /// Puts a task on a day (null: unscheduled), above <paramref name="before"/> (null, or a task that isn't there:
    /// at the bottom). The only way a project task should change its day, so DayOrder stays right.
    /// </summary>
    public static void Schedule(DataPayload data, TaskItem task, DateOnly? day, Guid? before, DateTimeOffset now)
    {
        if (task.Kind != TaskKind.Project) throw new InvalidOperationException("not a project task");
        if (day is { } d)
        {
            if (before == task.Id && task.ScheduledDate == d) return; // dropped where it was
            var tasks = Day(data, d);
            tasks.Remove(task);
            var index = tasks.FindIndex(t => t.Id == before);
            tasks.Insert(index < 0 ? tasks.Count : index, task);
            for (var i = 0; i < tasks.Count; i++) tasks[i].DayOrder = i;
        }
        task.ScheduledDate = day;
        task.UpdatedAt = now;
    }

    /// <summary>Adds a new To Do task on a day, in the project's active sprint if it has one. Null when the title is blank.</summary>
    public static TaskItem? AddTask(DataPayload data, Project project, Epic? epic, string title, DateOnly day, DateTimeOffset now)
    {
        if (ProjectList.AddTask(data, project, epic, title, now) is not { } task) return null;
        ProjectList.SetStatus(data, task, TaskItemStatus.ToDo, now);
        DataRules.SetSprint(task, SprintList.Active(data, project.Id), now);
        Schedule(data, task, day, null, now);
        return task;
    }

    /// <summary>A task that isn't done on a day before today.</summary>
    public static bool IsOverdue(TaskItem task, DateOnly today) =>
        task.Kind == TaskKind.Project && task.Status != TaskItemStatus.Done && task.ScheduledDate < today;

    /// <summary>What the "+" of a day offers: per Active project with an active sprint, that sprint's open tasks by epic (null: no epic, last).</summary>
    public static List<(Project Project, List<(Epic? Epic, List<TaskItem> Tasks)> Epics)> Pickable(DataPayload data)
    {
        var result = new List<(Project, List<(Epic?, List<TaskItem>)>)>();
        foreach (var project in ProjectList.InStatus(data, ProjectStatus.Active))
        {
            if (SprintList.Active(data, project.Id) is not { } sprint) continue;
            // What is being worked on first, the board's Backlog column last.
            var tasks = data.Tasks.Where(t => t.SprintId == sprint.Id && t.Status != TaskItemStatus.Done).OrderByDescending(t => t.Status).ThenBy(t => t.SortOrder).ToList();
            var epics = ProjectList.Epics(data, project.Id).Append<Epic?>(null)
                .Select(e => (e, tasks.Where(t => t.EpicId == e?.Id).ToList())).Where(x => x.Item2.Count > 0).ToList();
            if (epics.Count > 0) result.Add((project, epics));
        }
        return result;
    }

    /// <summary>The task the "+" offers that has exactly this title (case doesn't matter).</summary>
    public static TaskItem? PickableNamed(DataPayload data, string title) =>
        Pickable(data).SelectMany(p => p.Epics).SelectMany(e => e.Tasks).FirstOrDefault(t => t.Title.Trim().Equals(title.Trim(), StringComparison.CurrentCultureIgnoreCase));

    // ---------------------------------------------------------------- epic due dates

    /// <summary>All of its tasks are done (and it has some).</summary>
    public static bool IsFinished(DataPayload data, Epic epic)
    {
        var totals = ProjectList.Totals(data.Tasks.Where(t => t.EpicId == epic.Id));
        return totals.Total > 0 && totals.Open == 0;
    }

    /// <summary>Soon: within 3 days.</summary>
    public static DueState DueStateOf(DataPayload data, Epic epic, DateOnly today) =>
        epic.DueDate is not { } due ? DueState.None
        : due > today.AddDays(3) || IsFinished(data, epic) ? DueState.Normal
        : due < today ? DueState.Overdue : DueState.Soon;

    /// <summary>The epics of Active projects that are due on a day.</summary>
    public static List<Epic> DueOn(DataPayload data, DateOnly day) => [.. ActiveEpics(data).Where(e => e.DueDate == day)];

    /// <summary>The unfinished epics of Active projects that are overdue or due within 14 days, first due first.</summary>
    public static List<Epic> Deadlines(DataPayload data, DateOnly today) =>
        [.. ActiveEpics(data).Where(e => e.DueDate <= today.AddDays(14) && !IsFinished(data, e)).OrderBy(e => e.DueDate)];

    // ---------------------------------------------------------------- sprints

    /// <summary>A sprint's last day: as planned, or when it was really completed.</summary>
    public static DateOnly EndOf(Sprint sprint) =>
        sprint is { State: SprintState.Completed, CompletedAt: { } at } ? DateOnly.FromDateTime(at.LocalDateTime) : sprint.End;

    /// <summary>The active sprint should have been completed by now.</summary>
    public static bool IsOverdue(Sprint sprint, DateOnly today) => sprint.State == SprintState.Active && sprint.End < today;

    /// <summary>The sprints of Active projects that are on during a week, active ones first. The active one always covers today, also when it was started early or ran past its end.</summary>
    public static List<Sprint> SprintsIn(DataPayload data, DateOnly monday, DateOnly today) =>
        [.. ActiveSprints(data).Where(s =>
        {
            var (start, end) = (s.Start, EndOf(s));
            if (s.State == SprintState.Active) (start, end) = (start < today ? start : today, end > today ? end : today);
            return start <= monday.AddDays(6) && end >= monday;
        }).OrderBy(s => s.State != SprintState.Active)];

    /// <summary>The sprints of Active projects that start or end on a day.</summary>
    public static List<(Sprint Sprint, bool Ends)> SprintEdges(DataPayload data, DateOnly day) =>
        [.. ActiveSprints(data).Where(s => EndOf(s) == day).Select(s => (s, true)), .. ActiveSprints(data).Where(s => s.Start == day).Select(s => (s, false))];

    private static IEnumerable<Sprint> ActiveSprints(DataPayload data) =>
        ProjectList.InStatus(data, ProjectStatus.Active).SelectMany(p => SprintList.Sprints(data, p.Id).OrderBy(s => s.Start));

    private static IEnumerable<Epic> ActiveEpics(DataPayload data) =>
        ProjectList.InStatus(data, ProjectStatus.Active).SelectMany(p => ProjectList.Epics(data, p.Id));
}
