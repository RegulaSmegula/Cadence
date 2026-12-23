namespace Cadence.Core.Model;

/// <summary>The documents (notes) of a project: order, links and titles.</summary>
public static class DocumentList
{
    public const string Untitled = "Untitled document";

    public static string TitleOf(Document document) => string.IsNullOrWhiteSpace(document.Title) ? Untitled : document.Title;

    /// <summary>Newest first, by when they were created.</summary>
    public static IEnumerable<Document> NewestFirst(IEnumerable<Document> documents) =>
        documents.OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id);

    /// <summary>A document that isn't in the data yet.</summary>
    public static Document New(Project project, DateTimeOffset now) => new() { ProjectId = project.Id, CreatedAt = now, UpdatedAt = now };

    /// <summary>Links a document to an epic of its project, instead of what it was linked to.</summary>
    public static void Link(Document document, Epic epic, DateTimeOffset now)
    {
        if (epic.ProjectId != document.ProjectId) throw new InvalidOperationException("the epic belongs to another project");
        (document.EpicId, document.TaskId, document.UpdatedAt) = (epic.Id, null, now);
    }

    /// <summary>Links a document to a task of its project, instead of what it was linked to.</summary>
    public static void Link(Document document, TaskItem task, DateTimeOffset now)
    {
        if (task.ProjectId != document.ProjectId) throw new InvalidOperationException("the task belongs to another project");
        (document.EpicId, document.TaskId, document.UpdatedAt) = (null, task.Id, now);
    }

    public static void Unlink(Document document, DateTimeOffset now) =>
        (document.EpicId, document.TaskId, document.UpdatedAt) = (null, null, now);

    /// <summary>An epic or task goes away: documents linked to it stay, without the link.</summary>
    internal static void Unlink(DataPayload data, Guid target)
    {
        foreach (var document in data.Documents)
        {
            if (document.EpicId == target) document.EpicId = null;
            if (document.TaskId == target) document.TaskId = null;
        }
    }
}
