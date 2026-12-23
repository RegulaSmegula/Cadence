using CommunityToolkit.Mvvm.ComponentModel;
using Cadence.Core.Model;
using Cadence.Services;

namespace Cadence.ViewModels;

/// <summary>An open epic: its numbers, its description, which is saved while typing, and its documents.</summary>
public sealed partial class EpicDetailViewModel : ObservableObject, IDisposable
{
    private readonly DataService _data;

    internal EpicDetailViewModel(DataService data, Epic epic)
    {
        _data = data;
        ProjectId = epic.ProjectId;
        Epic = new EpicViewModel(epic.Id);
        Description = new(epic.DescriptionMd, (text, typing) =>
        {
            if (Find() is not { } found) return;
            found.DescriptionMd = text;
            data.MarkChanged(mergeKey: typing ? $"description {found.Id}" : null);
        });
        Documents = new(data, d => d.EpicId == epic.Id, () => App.Window.NewDocument(ProjectId, epic: Epic.Id));
        data.Changed += Refresh;
        Refresh();
    }

    public void Dispose() => _data.Changed -= Refresh;

    internal Guid ProjectId { get; }
    public EpicViewModel Epic { get; }
    public MarkdownEditViewModel Description { get; }
    public DocumentsViewModel Documents { get; }

    /// <summary>The epic was deleted, or other data without it was loaded.</summary>
    public event Action? Gone;

    private Epic? Find() => _data.Data.Epics.Find(e => e.Id == Epic.Id);

    private void Refresh()
    {
        if (Find() is not { } epic) { Gone?.Invoke(); return; }
        Epic.Update(_data.Data, epic, DashboardViewModel.Today);
        Description.Refresh(epic.DescriptionMd);
        Documents.Refresh();
    }
}
