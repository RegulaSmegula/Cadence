namespace Cadence.Core.Model;

// The stored model. Mutable classes: the App edits them in place and the
// DataStore serialises them. Instants are UTC; derived values (totals, progress, overdue) are never stored.

/// <summary>Quick item, group (toggle list) or project task. See <see cref="DataRules"/> for the invariants.</summary>
public sealed class TaskItem
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public TaskKind Kind { get; set; }
    public string Title { get; set; } = "";
    /// <summary>The Group a Quick item sits in.</summary>
    public Guid? ParentId { get; set; }
    public Guid? ProjectId { get; set; }
    public Guid? EpicId { get; set; }
    public Guid? SprintId { get; set; }
    /// <summary>Project tasks only.</summary>
    public TaskItemStatus Status { get; set; }
    /// <summary>Quick items: the checked state. Project tasks: set when Status becomes Done.</summary>
    public DateTimeOffset? CompletedAt { get; set; }
    /// <summary>Quick: the day list. Project: the week planner day.</summary>
    public DateOnly? ScheduledDate { get; set; }
    /// <summary>Quick items only.</summary>
    public TimeOnly? StartTime { get; set; }
    /// <summary>Fractional order within its container: a quick item's day or group, a project task's board column and backlog.</summary>
    public double SortOrder { get; set; }
    /// <summary>Project tasks: the order within <see cref="ScheduledDate"/> in the week planner (see <see cref="Planner"/>).</summary>
    public double DayOrder { get; set; }
    /// <summary>Groups only.</summary>
    public bool IsCollapsed { get; set; }
    public string? DescriptionMd { get; set; }
    public Priority Priority { get; set; }
    public DateOnly? DueDate { get; set; }
    public List<string> Tags { get; set; } = [];
    public List<TaskLink> Links { get; set; } = [];
    public List<ChecklistEntry> Checklist { get; set; } = [];
    public double? EstimateHours { get; set; }
    public List<TimeSession> Sessions { get; set; } = [];
    public int ManualAdjustmentMinutes { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class TaskLink
{
    public string Url { get; set; } = "";
    public string? Label { get; set; }
}

public sealed class ChecklistEntry
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Text { get; set; } = "";
    public bool IsDone { get; set; }
}

public sealed class TimeSession
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset Start { get; set; }
    public DateTimeOffset End { get; set; }
    public SessionEndReason EndReason { get; set; }
    public bool NeedsReview { get; set; }
}

public sealed class ActiveTimer
{
    public Guid TaskId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset LastConfirmedAt { get; set; }
    public DateTimeOffset? ReminderSentAt { get; set; }
    public Guid MachineId { get; set; }
    /// <summary>For "running on …" on the other PC, which only knows its own name.</summary>
    public string MachineName { get; set; } = "";
}

public sealed class Project
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Name { get; set; } = "";
    public ProjectStatus Status { get; set; } = ProjectStatus.Active;
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    /// <summary>File name in the data folder's assets/ (content-addressed).</summary>
    public string? ImageAsset { get; set; }
    public string Color { get; set; } = "";
    public string? DescriptionMd { get; set; }
    public double SortOrder { get; set; }
}

public sealed class Epic
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ProjectId { get; set; }
    public string Name { get; set; } = "";
    public string Color { get; set; } = "";
    public DateOnly? DueDate { get; set; }
    public string? DescriptionMd { get; set; }
    public double SortOrder { get; set; }
}

public sealed class Sprint
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ProjectId { get; set; }
    public string Name { get; set; } = "";
    public string? Goal { get; set; }
    public DateOnly Start { get; set; }
    public DateOnly End { get; set; }
    public SprintState State { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

/// <summary>A note in a project, in Markdown. It can be linked to one epic or one task of that project (see <see cref="DocumentList"/>).</summary>
public sealed class Document
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ProjectId { get; set; }
    public Guid? EpicId { get; set; }
    public Guid? TaskId { get; set; }
    /// <summary>May be empty: shown as <see cref="DocumentList.Untitled"/>.</summary>
    public string Title { get; set; } = "";
    public string? TextMd { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class Launcher
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public LauncherKind Kind { get; set; }
    public string Target { get; set; } = "";
    public string Title { get; set; } = "";
    public string? IconAsset { get; set; }
    public IconMode IconMode { get; set; }
    public double SortOrder { get; set; }
}

/// <summary>Settings that travel with the data file (machine-only settings live in machine.json).</summary>
public sealed class SharedSettings
{
    public BackgroundMode Background { get; set; } = BackgroundMode.Acrylic;
    public string GradientFrom { get; set; } = "#3A5BA0";
    public string GradientTo { get; set; } = "#8E5BA8";
    /// <summary>0: no reminders.</summary>
    public int ReminderIntervalMinutes { get; set; } = 60;
    public int ReminderTimeoutMinutes { get; set; } = 15;
}

/// <summary>Everything in data.json apart from the header.</summary>
public sealed class DataPayload
{
    public List<Project> Projects { get; set; } = [];
    public List<Epic> Epics { get; set; } = [];
    public List<Sprint> Sprints { get; set; } = [];
    public List<TaskItem> Tasks { get; set; } = [];
    /// <summary>Since schema version 2.</summary>
    public List<Document> Documents { get; set; } = [];
    public List<Launcher> Launchers { get; set; } = [];
    public SharedSettings Settings { get; set; } = new();
    /// <summary>The one running timer, if any (at most one overall, by construction).</summary>
    public ActiveTimer? Timer { get; set; }
}
