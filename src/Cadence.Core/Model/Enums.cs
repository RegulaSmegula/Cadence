namespace Cadence.Core.Model;

public enum TaskKind { Quick, Group, Project }

/// <summary>Project task status. Not "TaskStatus": that clashes with System.Threading.Tasks.TaskStatus under implicit usings.</summary>
public enum TaskItemStatus { Backlog, ToDo, InProgress, Review, Done }

public enum Priority { None, Low, Medium, High, Urgent }

public enum ProjectStatus { Backlog, Active, Done }

public enum SprintState { Planned, Active, Completed }

public enum SessionEndReason { Manual, ReminderNo, ReminderTimeout, Suspend, Shutdown, Recovered, SwitchedTask }

public enum LauncherKind { Url, Path }

public enum IconMode { Auto, Custom }

public enum BackgroundMode { Solid, Mica, MicaAlt, Acrylic, Gradient }
