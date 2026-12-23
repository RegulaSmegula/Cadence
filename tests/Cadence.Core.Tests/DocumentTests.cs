using System.Text.Json;
using Cadence.Core.Model;
using Cadence.Core.Storage;

namespace Cadence.Core.Tests;

public class DocumentTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    private readonly StoreFixture _f = new();
    private readonly DataPayload _data = new();
    private readonly Project _project = new() { Name = "Lighthouse" };
    private readonly Project _other = new() { Name = "Garden" };
    private readonly Epic _epic;
    private readonly TaskItem _task;

    public DocumentTests()
    {
        ProjectList.Add(_data, _project);
        ProjectList.Add(_data, _other);
        ProjectList.Add(_data, _epic = new Epic { ProjectId = _project.Id, Name = "Lamp" });
        _task = ProjectList.AddTask(_data, _project, _epic, "Order the lens", Now)!;
    }

    public void Dispose() => _f.Dispose();

    private Document Add(string title, DateTimeOffset? at = null)
    {
        var document = DocumentList.New(_project, at ?? Now);
        document.Title = title;
        _data.Documents.Add(document);
        return document;
    }

    [Fact]
    public void Newest_first_by_creation_not_by_edit()
    {
        var old = Add("old");
        Add("new", Now.AddHours(1));
        old.UpdatedAt = Now.AddDays(1);
        Assert.Equal(["new", "old"], DocumentList.NewestFirst(_data.Documents).Select(d => d.Title));
        Assert.Equal(DocumentList.Untitled, DocumentList.TitleOf(Add(" ")));
    }

    [Fact]
    public void A_document_has_one_link_within_its_project()
    {
        var document = Add("a");
        DocumentList.Link(document, _epic, Now);
        DocumentList.Link(document, _task, Now);
        Assert.Equal((null, _task.Id), (document.EpicId, document.TaskId));
        Assert.Empty(DataRules.Validate(_data));

        var elsewhere = new Epic { ProjectId = _other.Id };
        Assert.Throws<InvalidOperationException>(() => DocumentList.Link(document, elsewhere, Now));
        Assert.Throws<InvalidOperationException>(() => DocumentList.Link(document, new TaskItem { ProjectId = _other.Id }, Now));
        DocumentList.Unlink(document, Now);
        Assert.Null(document.TaskId);

        document.EpicId = elsewhere.Id;
        document.TaskId = Guid.NewGuid();
        Assert.Equal(3, DataRules.Validate(_data).Count(e => e.Contains("'a'")));
        document.ProjectId = Guid.NewGuid();
        Assert.Contains(DataRules.Validate(_data), e => e.Contains("unknown project"));
    }

    [Fact]
    public void Documents_stay_when_what_they_are_linked_to_goes_away_and_undo_links_them_again()
    {
        var toEpic = Add("epic").Id;
        var toTask = Add("task").Id;
        DocumentList.Link(_data.Documents[0], _epic, Now);
        DocumentList.Link(_data.Documents[1], _task, Now);
        var history = new UndoHistory();
        history.Reset(_data);

        foreach (var change in (Action[])[
            () => ProjectList.Delete(_data, _data.Epics.Single(), Now),
            () => ProjectList.Delete(_data, _data.Tasks.Single()),
            () => DataRules.SetProject(_data, _data.Tasks.Single(), _other, Now),
            () => ProjectList.Delete(_data, _data.Projects.Single(p => p.Id == _project.Id))])
        {
            change();
            Assert.Empty(DataRules.Validate(_data));
            Assert.Equal(_data.Projects.Exists(p => p.Id == _project.Id) ? 2 : 0, _data.Documents.Count);
            Assert.DoesNotContain(_data.Documents, d => d.Id == toEpic && d.EpicId is not null && _data.Epics.Count == 0);
            Assert.True(history.Record(_data, Now));
            Assert.True(history.Undo(_data, Now, out _));
            Assert.Equal(_epic.Id, _data.Documents.Single(d => d.Id == toEpic).EpicId);
            Assert.Equal(_task.Id, _data.Documents.Single(d => d.Id == toTask).TaskId);
            Assert.Empty(DataRules.Validate(_data));
        }
    }

    [Fact]
    public void Search_finds_titles_and_texts_but_not_file_names_of_images()
    {
        Add("Meeting notes").TextMd = $"Agreed on the **budget**\n{Markdown.Image("ab12cd.png", "sketch of the lens")}";
        _epic.DescriptionMd = "The budget is tight";
        var hits = Search.Find(_data, "budget");
        Assert.Equal([SearchKind.Epic, SearchKind.Document], hits.Select(h => h.Kind));
        Assert.Equal(("Meeting notes", "Agreed on the **budget**"), (hits[1].Title, hits[1].Detail));
        Assert.Equal("Lighthouse", Search.Find(_data, "meeting").Single().Detail);
        Assert.Contains(Search.Find(_data, "sketch"), h => h.Kind == SearchKind.Document);
        Assert.Empty(Search.Find(_data, "ab12"));
        Assert.Empty(Search.Find(_data, "assets"));
    }

    // ---------------------------------------------------------------- the file

    /// <summary>As version 0.12.1 wrote it (schema version 1): no documents.</summary>
    private const string Version1 = """
        {"header":{"schemaVersion":1,"revision":7,"parentRevision":6,"writtenBy":"11111111-1111-1111-1111-111111111111","writtenByName":"DESKTOP","writtenAt":"2026-12-23T09:00:00+00:00","contentHash":"abc","lineage":[{"revision":7,"machineId":"11111111-1111-1111-1111-111111111111","hash":"abc"}]},
        "payload":{"projects":[{"id":"22222222-2222-2222-2222-222222222222","name":"Lighthouse","status":"Active","color":"#3A5BA0","descriptionMd":"kept","sortOrder":0}],"epics":[],"sprints":[],
        "tasks":[{"id":"33333333-3333-3333-3333-333333333333","kind":"Project","title":"Write intro","projectId":"22222222-2222-2222-2222-222222222222","status":"InProgress","sortOrder":0,"dayOrder":0,"isCollapsed":false,"descriptionMd":"- [ ] a","priority":"None","tags":[],"links":[],"checklist":[],"sessions":[],"manualAdjustmentMinutes":0,"createdAt":"2026-12-21T09:00:00+00:00","updatedAt":"2026-12-21T09:00:00+00:00"}],
        "launchers":[],"settings":{"background":"Acrylic","gradientFrom":"#3A5BA0","gradientTo":"#8E5BA8","reminderIntervalMinutes":60,"reminderTimeoutMinutes":15}}}
        """;

    [Fact]
    public void Data_of_schema_version_1_loads_unchanged_and_is_saved_as_the_current_version()
    {
        Directory.CreateDirectory(_f.DataFolder);
        var store = _f.Desktop();
        File.WriteAllText(store.DataPath, Version1);
        var data = store.Load();
        Assert.Empty(DataRules.Validate(data));
        Assert.Empty(data.Documents);
        Assert.Equal(("kept", "- [ ] a"), (data.Projects.Single().DescriptionMd, data.Tasks.Single().DescriptionMd));

        // Everything that was in the old file is in the new one.
        Assert.Equal(SaveResult.Saved, store.Save(data));
        using var before = JsonDocument.Parse(Version1);
        using var after = JsonDocument.Parse(File.ReadAllText(store.DataPath));
        foreach (var property in before.RootElement.GetProperty("payload").EnumerateObject())
            Assert.True(JsonElement.DeepEquals(property.Value, after.RootElement.GetProperty("payload").GetProperty(property.Name)), property.Name);
        Assert.Equal((2, 8), (after.RootElement.GetProperty("header").GetProperty("schemaVersion").GetInt32(), store.Loaded!.Revision));

        // The snapshot taken before that save is still the old file, and can be restored.
        var snapshot = Assert.Single(store.ListSnapshots());
        Assert.Equal(Version1, File.ReadAllText(snapshot.Path));
        store.SaveOnTop(DataStore.ReadFile(snapshot.Path).Payload, "before-restore");
        Assert.Equal("Write intro", _f.Desktop().Load().Tasks.Single().Title);
    }

    [Fact]
    public void Documents_are_saved_and_loaded()
    {
        var document = Add("Café");
        document.TextMd = "a\nb";
        DocumentList.Link(document, _task, Now);
        Assert.Equal(SaveResult.Saved, _f.Desktop().Save(_data));
        var loaded = _f.Desktop().Load().Documents.Single();
        Assert.Equal((document.Id, "Café", "a\nb", _task.Id, Now), (loaded.Id, loaded.Title, loaded.TextMd, loaded.TaskId, loaded.CreatedAt));
    }

    [Fact]
    public void A_newer_file_is_never_overwritten()
    {
        var store = _f.Desktop();
        store.Load();
        store.Save(_data);
        var newer = File.ReadAllText(store.DataPath).Replace($"\"schemaVersion\": {DataStore.SchemaVersion}", "\"schemaVersion\": 99").Replace($"\"schemaVersion\":{DataStore.SchemaVersion}", "\"schemaVersion\":99");
        File.WriteAllText(store.DataPath, newer);
        Assert.Equal(SaveResult.Unreadable, store.Save(_data));
        Assert.Throws<DataFileException>(() => store.SaveOnTop(_data, "before-restore"));
        Assert.Equal(newer, File.ReadAllText(store.DataPath));
    }
}
