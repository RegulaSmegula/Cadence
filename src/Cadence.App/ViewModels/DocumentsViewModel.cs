using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Media;
using Cadence.Core.Model;
using Cadence.Services;

namespace Cadence.ViewModels;

/// <summary>A document in a list.</summary>
public sealed partial class DocumentRow(Guid id) : ObservableObject
{
    public Guid Id { get; } = id;
    public string Title { get; private set; } = "";
    /// <summary>The first line of its text.</summary>
    public string Preview { get; private set; } = "";
    /// <summary>The epic or task it's linked to.</summary>
    public string Link { get; private set; } = "";
    /// <summary>The epic's colour, or the project's for a task.</summary>
    public SolidColorBrush? LinkBrush { get; private set; }
    public string Created { get; private set; } = "";
    public string Tip { get; private set; } = "";

    internal void Update(DataPayload data, Document document, bool showLink)
    {
        Title = DocumentList.TitleOf(document);
        Preview = Markdown.Preview(document.TextMd);
        var epic = data.Epics.Find(e => e.Id == document.EpicId);
        Link = !showLink ? "" : epic?.Name ?? data.Tasks.Find(t => t.Id == document.TaskId)?.Title ?? "";
        LinkBrush = Ui.Brush(epic?.Color ?? data.Projects.Find(p => p.Id == document.ProjectId)?.Color);
        Created = document.CreatedAt.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        Tip = Ui.Stamps(document.CreatedAt, document.UpdatedAt);
        OnPropertyChanged(string.Empty);
    }

    public override string ToString() => string.Join(", ", new[] { Title, Link.Length > 0 ? $"linked to {Link}" : "", Created }.Where(s => s.Length > 0));
}

/// <summary>
/// A list of documents, newest first: those of a project, or those linked to an epic or task. The owner calls
/// <see cref="Refresh"/> when the data changed. In the latter case every row would show the same link, so none does.
/// With more than <paramref name="limit"/>, the rest shows on request: a list in a page doesn't scroll by itself.
/// </summary>
public sealed partial class DocumentsViewModel(DataService data, Func<Document, bool> isIn, Action create, bool showLinks = false, int limit = int.MaxValue) : ObservableObject
{
    private readonly Dictionary<Guid, DocumentRow> _rows = [];

    public ObservableCollection<DocumentRow> Rows { get; } = [];

    [ObservableProperty]
    public partial bool IsEmpty { get; set; } = true;

    /// <summary>"Show all 12"; empty when they all fit.</summary>
    [ObservableProperty]
    public partial string MoreText { get; set; } = "";

    private bool _showAll;

    [RelayCommand]
    private void ToggleAll()
    {
        _showAll = !_showAll;
        Refresh();
    }

    [RelayCommand]
    private void New() => create();

    internal void Refresh()
    {
        var wanted = new List<DocumentRow>();
        var all = DocumentList.NewestFirst(data.Data.Documents.Where(isIn)).ToList();
        MoreText = all.Count <= limit ? "" : _showAll ? "Show fewer" : $"Show all {all.Count}";
        foreach (var document in _showAll ? all : all.Take(limit))
        {
            if (!_rows.TryGetValue(document.Id, out var row)) _rows[document.Id] = row = new DocumentRow(document.Id);
            row.Update(data.Data, document, showLinks);
            wanted.Add(row);
        }
        Ui.Sync(Rows, wanted);
        IsEmpty = wanted.Count == 0;
    }
}
