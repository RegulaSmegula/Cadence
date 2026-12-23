using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;
using Cadence.Core.Model;
using Cadence.Services;

namespace Cadence.ViewModels;

/// <summary>An open document. Every edit goes into the data at once, like a task's.</summary>
public sealed partial class DocumentViewModel : ObservableObject, IDisposable
{
    private readonly DataService _data;
    private readonly bool _createdHere;
    private Document _document;
    private string _title;

    /// <param name="isNew">It isn't in the data yet: the first edit adds it, so closing it untouched leaves nothing behind.</param>
    internal DocumentViewModel(DataService data, Document document, bool isNew)
    {
        _data = data;
        _document = document;
        _title = document.Title;
        IsNew = _createdHere = isNew;
        Text = new(document.TextMd, (text, typing) => Change(() => _document.TextMd = text, typing ? $"document text {Id}" : null))
        {
            IsEditing = document.TextMd is null,
        };
        data.Changed += Refresh;
        Refresh();
    }

    public void Dispose()
    {
        _data.Changed -= Refresh;
        // Emptied again before it was closed for the first time.
        if (!_createdHere || IsNew || _document.Title.Length > 0 || _document.TextMd is not null || _data.Data.Documents.RemoveAll(d => d.Id == Id) == 0) return;
        _data.MarkChanged();
    }

    internal Guid Id => _document.Id;
    internal bool IsNew { get; private set; }

    /// <summary>The document was deleted, or other data without it was loaded.</summary>
    public event Action? Gone;

    private void Change(Action change, string? mergeKey = null)
    {
        if (IsNew)
        {
            IsNew = false;
            _data.Data.Documents.Add(_document);
        }
        change();
        _document.UpdatedAt = DateTimeOffset.UtcNow;
        _data.MarkChanged(mergeKey: mergeKey); // raises Changed, which refreshes this
    }

    public string Title
    {
        get => _title;
        set
        {
            if (value == _title) return;
            _title = value;
            if (value.Trim() is var title && title != _document.Title) Change(() => _document.Title = title, $"document title {Id}");
        }
    }

    public MarkdownEditViewModel Text { get; }

    public string Project { get; private set; } = "";
    public SolidColorBrush? ProjectBrush { get; private set; }
    public string Stamps => Ui.Stamps(_document.CreatedAt, _document.UpdatedAt);

    // ---------------------------------------------------------------- link

    /// <summary>The epic or task it's linked to.</summary>
    public string Link { get; private set; } = "";
    public SolidColorBrush? LinkBrush { get; private set; }
    public string LinkTip { get; private set; } = "";
    public bool HasLink => _document.EpicId is not null || _document.TaskId is not null;

    /// <summary>The project's epics, then its open tasks, with the text in their name.</summary>
    internal List<Choice> SuggestLinks(string text)
    {
        var data = _data.Data;
        return [.. ProjectList.Epics(data, _document.ProjectId).Select(e => new Choice(e.Id, e.Name, e.Color))
            .Concat(ProjectList.Tasks(data, _document.ProjectId).Where(t => t.Status != TaskItemStatus.Done)
                .OrderByDescending(t => t.UpdatedAt).Select(t => new Choice(t.Id, t.Title)))
            .Where(c => c.Name.Contains(text.Trim(), StringComparison.CurrentCultureIgnoreCase)).Take(50)];
    }

    internal void LinkTo(Guid id)
    {
        if (_data.Data.Epics.Find(e => e.Id == id && e.ProjectId == _document.ProjectId) is { } epic) Change(() => DocumentList.Link(_document, epic, DateTimeOffset.UtcNow));
        else if (_data.Data.Tasks.Find(t => t.Id == id && t.ProjectId == _document.ProjectId) is { } task) Change(() => DocumentList.Link(_document, task, DateTimeOffset.UtcNow));
    }

    internal void Unlink() => Change(() => DocumentList.Unlink(_document, DateTimeOffset.UtcNow));

    internal void OpenLink()
    {
        if (_document.EpicId is { } epic) App.Window.OpenEpicDetail(epic);
        else if (_document.TaskId is { } task) App.Window.OpenTask(task);
    }

    // ---------------------------------------------------------------- refresh

    private void Refresh()
    {
        var data = _data.Data;
        var project = data.Projects.Find(p => p.Id == _document.ProjectId);
        var document = IsNew && project is not null ? _document : data.Documents.Find(d => d.Id == Id);
        if (document is null) { Gone?.Invoke(); return; }
        if (document != _document) // undo, or reloaded from disk
        {
            _document = document;
            _title = document.Title;
        }
        Text.Refresh(document.TextMd);
        Project = project?.Name ?? "";
        ProjectBrush = Ui.Brush(project?.Color);
        var epic = data.Epics.Find(e => e.Id == document.EpicId);
        Link = epic?.Name ?? data.Tasks.Find(t => t.Id == document.TaskId)?.Title ?? "";
        LinkBrush = Ui.Brush(epic?.Color ?? project?.Color);
        LinkTip = epic is null ? "Open the task" : "Open the epic";
        OnPropertyChanged(string.Empty);
    }
}
