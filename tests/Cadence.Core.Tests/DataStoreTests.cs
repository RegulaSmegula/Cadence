using System.Text;
using Cadence.Core.Model;
using Cadence.Core.Storage;

namespace Cadence.Core.Tests;

public sealed class FakeClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => Now;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

/// <summary>A temp folder with a data folder plus one machine-local root per simulated PC.</summary>
public sealed class StoreFixture : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), $"pd-test-{Guid.NewGuid():N}");
    public string DataFolder => Path.Combine(Root, "Data");
    public FakeClock Clock { get; } = new(new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero));
    public Guid DesktopId { get; } = Guid.NewGuid();
    public Guid LaptopId { get; } = Guid.NewGuid();

    /// <summary>A fresh store, as a newly started process on that PC would create it.</summary>
    public DataStore Desktop(string? dataFolder = null) => new(dataFolder ?? DataFolder, Path.Combine(Root, "desktop"), DesktopId, "DESKTOP", Clock);
    public DataStore Laptop(string? dataFolder = null) => new(dataFolder ?? DataFolder, Path.Combine(Root, "laptop"), LaptopId, "LAPTOP", Clock);

    public void Dispose()
    {
        try { Directory.Delete(Root, true); } catch (IOException) { }
    }
}

public class DataStoreTests : IDisposable
{
    private readonly StoreFixture _f = new();
    public void Dispose() => _f.Dispose();

    private static DataPayload Payload(string title)
    {
        var project = new Project { Name = "Lighthouse", Color = "#3A5BA0" };
        return new DataPayload
        {
            Projects = [project],
            Tasks =
            [
                new TaskItem { Kind = TaskKind.Quick, Title = title, ScheduledDate = new DateOnly(2026, 12, 21), StartTime = new TimeOnly(10, 0) },
                new TaskItem { Kind = TaskKind.Project, ProjectId = project.Id, Title = "Write intro", Status = TaskItemStatus.InProgress },
            ],
        };
    }

    private static string FirstTitle(DataPayload p) => p.Tasks[0].Title;

    [Fact]
    public void First_save_creates_revision_1_and_round_trips()
    {
        var desktop = _f.Desktop();
        Assert.Empty(desktop.Load().Tasks);
        Assert.Null(desktop.Loaded);

        Assert.Equal(SaveResult.Saved, desktop.Save(Payload("Gym")));
        var h = desktop.Loaded!;
        Assert.Equal((1, 0, DataStore.SchemaVersion), (h.Revision, h.ParentRevision, h.SchemaVersion));
        Assert.Equal((_f.DesktopId, "DESKTOP", _f.Clock.Now), (h.WrittenBy, h.WrittenByName, h.WrittenAt));
        Assert.Equal([new LineageEntry(1, _f.DesktopId, h.ContentHash)], h.Lineage);

        var text = File.ReadAllText(desktop.DataPath);
        Assert.True(text.IndexOf("\"header\"", StringComparison.Ordinal) < text.IndexOf("\"payload\"", StringComparison.Ordinal));
        Assert.Contains("\"InProgress\"", text); // enums as strings, camelCase names
        Assert.Contains("\"scheduledDate\"", text);
        Assert.False(File.Exists(Path.Combine(_f.DataFolder, ".data.json.tmp")));
        Assert.Equal(File.ReadAllBytes(desktop.DataPath), File.ReadAllBytes(desktop.LastWrittenPath));

        var again = _f.Desktop();
        var loaded = again.Load();
        Assert.True(again.Loaded!.SameVersion(h));
        Assert.Equal("Gym", FirstTitle(loaded));
        Assert.Equal(new TimeOnly(10, 0), loaded.Tasks[0].StartTime);
        Assert.Equal(TaskItemStatus.InProgress, loaded.Tasks[1].Status);
    }

    [Fact]
    public void Header_only_read_matches_full_read_for_large_files_payload_first_and_bom()
    {
        var desktop = _f.Desktop();
        var big = Payload("x");
        for (var i = 0; i < 2000; i++) big.Tasks.Add(new TaskItem { Title = $"task {i}" });
        desktop.Save(big);
        Assert.True(new FileInfo(desktop.DataPath).Length > 100_000);
        Assert.True(DataStore.ReadHeader(desktop.DataPath)!.SameVersion(DataStore.ReadFile(desktop.DataPath).Header));

        // Hand-edited: payload before header, with a BOM.
        var file = DataStore.ReadFile(desktop.DataPath);
        var json = $"{{\"payload\":{{\"tasks\":[]}},\"header\":{{\"schemaVersion\":1,\"revision\":7,\"contentHash\":\"abc\"}}}}";
        var path = Path.Combine(_f.Root, "odd.json");
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(json)]);
        Assert.Equal(7, DataStore.ReadHeader(path)!.Revision);
        Assert.Equal(7, DataStore.ReadFile(path).Header.Revision);
        Assert.Null(DataStore.ReadHeader(Path.Combine(_f.Root, "missing.json")));
    }

    [Fact]
    public void Unreadable_or_newer_files_throw()
    {
        var path = Path.Combine(_f.Root, "data.json");
        Directory.CreateDirectory(_f.Root);
        File.WriteAllText(path, "{\"header\":{\"schemaVersion\":1,\"revis");
        Assert.Throws<DataFileException>(() => DataStore.ReadFile(path));
        Assert.Throws<DataFileException>(() => DataStore.ReadHeader(path));
        File.WriteAllText(path, "{\"header\":{\"schemaVersion\":99,\"revision\":1},\"payload\":{}}");
        Assert.Contains("newer", Assert.Throws<DataFileException>(() => DataStore.ReadFile(path)).Message);
        File.WriteAllText(path, "[]");
        Assert.Throws<DataFileException>(() => DataStore.ReadHeader(path));

        var store = new DataStore(_f.Root, Path.Combine(_f.Root, "local"), Guid.NewGuid(), "PC", _f.Clock);
        Assert.Throws<DataFileException>(() => store.Load());
    }

    [Fact]
    public void Revisions_chain_and_lineage_keeps_one_entry_per_writing_session_capped_at_50()
    {
        var desktop = _f.Desktop();
        desktop.Load();
        for (var i = 0; i < 3; i++) desktop.Save(Payload($"d{i}"));
        Assert.Equal((3, 2), (desktop.Loaded!.Revision, desktop.Loaded.ParentRevision));
        Assert.Equal([new LineageEntry(3, _f.DesktopId, desktop.Loaded.ContentHash)], desktop.Loaded.Lineage);

        var laptop = _f.Laptop();
        laptop.Load();
        laptop.Save(Payload("l"));
        Assert.Equal([3L, 4L], laptop.Loaded!.Lineage.Select(e => e.Revision));

        for (var i = 0; i < 60; i++)
        {
            var store = i % 2 == 0 ? _f.Desktop() : _f.Laptop();
            store.Load();
            store.Save(Payload($"{i}"));
        }
        var last = DataStore.ReadHeader(desktop.DataPath)!;
        Assert.Equal(64, last.Revision);
        Assert.Equal(DataStore.LineageCap, last.Lineage.Count);
        Assert.Equal(64, last.Lineage[^1].Revision);
        Assert.Equal(15, last.Lineage[0].Revision);
    }

    [Fact]
    public void External_change_blocks_the_save_then_keep_mine_writes_on_top()
    {
        var desktop = _f.Desktop();
        desktop.Load();
        desktop.Save(Payload("one"));
        var desktopUnsaved = Payload("desktop edit");

        var laptop = _f.Laptop();
        laptop.Load();
        laptop.Save(Payload("laptop edit"));
        var theirs = laptop.Loaded!;

        Assert.True(desktop.ChangedOnDisk()!.SameVersion(theirs));
        Assert.Equal(SaveResult.ExternalChange, desktop.Save(desktopUnsaved));
        Assert.True(DataStore.ReadHeader(desktop.DataPath)!.SameVersion(theirs)); // nothing written

        desktop.SaveOnTop(desktopUnsaved, "before-keep-mine");
        Assert.Equal((3, 2), (desktop.Loaded!.Revision, desktop.Loaded.ParentRevision));
        Assert.True(desktop.Loaded.Contains(theirs));
        Assert.Null(desktop.ChangedOnDisk());
        Assert.Equal("desktop edit", FirstTitle(_f.Laptop().Load()));
        var snapshot = Assert.Single(desktop.ListSnapshots(), s => s.Reason == "before-keep-mine");
        Assert.Equal("laptop edit", FirstTitle(DataStore.ReadFile(snapshot.Path).Payload));
    }

    [Fact]
    public void Load_theirs_keeps_unsaved_changes_in_a_snapshot()
    {
        var desktop = _f.Desktop();
        desktop.Load();
        desktop.Save(Payload("one"));
        var laptop = _f.Laptop();
        laptop.Load();
        laptop.Save(Payload("laptop edit"));

        desktop.SnapshotPayload(Payload("desktop unsaved"), "before-load-theirs");
        Assert.Equal("laptop edit", FirstTitle(desktop.Load()));
        Assert.Null(desktop.ChangedOnDisk());
        var snapshot = Assert.Single(desktop.ListSnapshots(), s => s.Reason == "before-load-theirs");
        Assert.Equal("desktop unsaved", FirstTitle(DataStore.ReadFile(snapshot.Path).Payload));
    }

    [Fact]
    public void Stale_sync_that_overwrote_my_save_is_a_divergence_and_restore_mine_puts_it_back()
    {
        var desktop = _f.Desktop();
        desktop.Load();
        desktop.Save(Payload("r1"));
        var laptop = _f.Laptop();
        laptop.Load();
        laptop.Save(Payload("laptop r2"));
        var staleLaptopFile = File.ReadAllBytes(laptop.DataPath);

        desktop = _f.Desktop();
        desktop.Load();
        desktop.Save(Payload("desktop r3")); // builds on r2; last-written = r3

        // The sync client lags and puts the laptop's r2 back over the desktop's r3.
        File.WriteAllBytes(desktop.DataPath, staleLaptopFile);
        desktop = _f.Desktop();
        desktop.Load();
        var divergence = desktop.CheckDivergence();
        Assert.NotNull(divergence);
        Assert.Equal(3, divergence.Mine.Revision);
        Assert.Equal((2L, "LAPTOP"), (divergence.Current!.Revision, divergence.Current.WrittenByName));

        Assert.Equal("desktop r3", FirstTitle(desktop.RestoreMine()));
        Assert.Equal(3, desktop.Loaded!.Revision); // on top of r2
        Assert.Equal("desktop r3", FirstTitle(_f.Desktop().Load()));
        Assert.Contains(desktop.ListSnapshots(), s => s.Reason == "before-restore-mine");
        var reloaded = _f.Desktop();
        reloaded.Load();
        Assert.Null(reloaded.CheckDivergence());
    }

    [Fact]
    public void Use_current_data_snapshots_mine_and_clears_the_divergence()
    {
        var desktop = _f.Desktop();
        desktop.Load();
        desktop.Save(Payload("desktop"));
        var other = Path.Combine(_f.Root, "other");
        var laptop = _f.Laptop(other);
        laptop.Load();
        laptop.Save(Payload("laptop, unrelated history"));
        File.Copy(laptop.DataPath, desktop.DataPath, overwrite: true);

        desktop = _f.Desktop();
        desktop.Load();
        Assert.NotNull(desktop.CheckDivergence());
        desktop.DiscardMine();
        Assert.Null(desktop.CheckDivergence());
        Assert.False(File.Exists(desktop.LastWrittenPath));
        var snapshot = Assert.Single(desktop.ListSnapshots(), s => s.Reason == "mine-not-used");
        Assert.Equal("desktop", FirstTitle(DataStore.ReadFile(snapshot.Path).Payload));
    }

    [Fact]
    public void No_divergence_when_the_other_pc_built_on_my_save_however_often_it_saved()
    {
        var desktop = _f.Desktop();
        desktop.Load();
        desktop.Save(Payload("desktop"));
        var laptop = _f.Laptop();
        laptop.Load();
        for (var i = 0; i < 80; i++) laptop.Save(Payload($"laptop {i}"));

        desktop = _f.Desktop();
        desktop.Load();
        Assert.Null(desktop.CheckDivergence());
    }

    [Fact]
    public void Missing_data_file_with_a_last_save_on_this_pc_is_a_divergence()
    {
        var desktop = _f.Desktop();
        desktop.Load();
        desktop.Save(Payload("desktop"));
        File.Delete(desktop.DataPath);

        desktop = _f.Desktop();
        Assert.Empty(desktop.Load().Tasks);
        var divergence = desktop.CheckDivergence();
        Assert.NotNull(divergence);
        Assert.Null(divergence.Current);
        Assert.Equal("desktop", FirstTitle(desktop.RestoreMine()));
        Assert.Equal(2, desktop.Loaded!.Revision);
    }

    [Fact]
    public void Conflict_copies_are_found_and_can_be_moved_to_snapshots()
    {
        var desktop = _f.Desktop();
        desktop.Load();
        desktop.Save(Payload("one"));
        File.Copy(desktop.DataPath, Path.Combine(_f.DataFolder, "data (1).json"));
        File.WriteAllText(Path.Combine(_f.DataFolder, "data_conflict.json"), "{}");
        File.WriteAllText(Path.Combine(_f.DataFolder, ".data.json.tmp"), "{}");
        File.WriteAllText(Path.Combine(_f.DataFolder, "notes.json"), "{}");

        var copies = desktop.FindConflictCopies();
        Assert.Equal(["data (1).json", "data_conflict.json"], copies.Select(Path.GetFileName));

        var moved = desktop.DismissConflictCopy(copies[0]);
        Assert.Equal("conflict-copy", moved.Reason);
        Assert.Equal("one", FirstTitle(DataStore.ReadFile(moved.Path).Payload));
        Assert.Equal(["data_conflict.json"], desktop.FindConflictCopies().Select(Path.GetFileName));
    }

    [Fact]
    public void Snapshot_before_the_first_save_of_a_session_and_every_30_minutes()
    {
        var desktop = _f.Desktop();
        desktop.Load();
        desktop.Save(Payload("r1"));
        Assert.Empty(desktop.ListSnapshots()); // nothing on disk to snapshot yet

        desktop = _f.Desktop(); // App restart
        desktop.Load();
        desktop.Save(Payload("r2"));
        Assert.Equal("r1", FirstTitle(DataStore.ReadFile(Assert.Single(desktop.ListSnapshots()).Path).Payload));

        _f.Clock.Now += TimeSpan.FromMinutes(10);
        desktop.Save(Payload("r3"));
        Assert.Single(desktop.ListSnapshots());

        _f.Clock.Now += TimeSpan.FromMinutes(25);
        desktop.Save(Payload("r4"));
        Assert.Equal(2, desktop.ListSnapshots().Count);
        Assert.Equal("r3", FirstTitle(DataStore.ReadFile(desktop.ListSnapshots()[0].Path).Payload));
    }

    [Fact]
    public void Retention_keeps_the_newest_48_plus_one_per_day_for_30_days()
    {
        var now = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        var snapshots = new List<SnapshotInfo>();
        for (var i = 0; i < 100; i++) snapshots.Add(new SnapshotInfo($"h{i}", now.AddMinutes(-30 * i), "auto")); // ~2 days, every 30 min
        for (var d = 3; d <= 40; d++)
        {
            snapshots.Add(new SnapshotInfo($"d{d}a", now.AddDays(-d).AddHours(-1), "auto"));
            snapshots.Add(new SnapshotInfo($"d{d}b", now.AddDays(-d).AddHours(-3), "auto"));
        }

        var expired = DataStore.SelectExpired(snapshots, now, TimeZoneInfo.Utc).Select(s => s.Path).ToHashSet();
        var kept = snapshots.Select(s => s.Path).Where(p => !expired.Contains(p)).ToHashSet();

        for (var i = 0; i < 48; i++) Assert.Contains($"h{i}", kept);
        Assert.Contains("h73", kept);       // 19 Dec 23:30: the newest of that day
        Assert.DoesNotContain("h99", kept); // also 19 Dec
        Assert.DoesNotContain("h60", kept); // 20 Dec, whose newest (h25) is among the 48
        for (var d = 3; d <= 29; d++)
        {
            Assert.Contains($"d{d}a", kept);
            Assert.DoesNotContain($"d{d}b", kept);
        }
        Assert.DoesNotContain("d31a", kept); // older than 30 days
        Assert.DoesNotContain("d40a", kept);
    }

    [Fact]
    public void Snapshots_are_pruned_when_taken()
    {
        var desktop = _f.Desktop();
        desktop.Load();
        desktop.Save(Payload("r1"));
        for (var i = 0; i < 60; i++)
        {
            _f.Clock.Now += TimeSpan.FromMinutes(1);
            desktop.TakeSnapshot("manual");
        }
        Assert.Equal(DataStore.KeepLatestSnapshots, desktop.ListSnapshots().Count);
    }

    [Fact]
    public void Assets_are_stored_once_by_content()
    {
        var store = new DataStore(_f.Root, Path.Combine(_f.Root, "local"), Guid.NewGuid(), "PC", _f.Clock);
        var name = store.AddAsset([1, 2, 3], ".png");
        Assert.Equal(name, store.AddAsset([1, 2, 3], ".png"));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(store.AssetPath(name)!));
        Assert.Single(Directory.GetFiles(store.AssetsFolder));
        Assert.Null(store.AssetPath("missing.png"));
        File.WriteAllBytes(Path.Combine(store.AssetsFolder, "missing.png"), [1]); // synced later
        Assert.NotNull(store.AssetPath("missing.png"));
        Assert.Null(store.AssetPath(@"..\data.json"));
        Assert.Null(store.AssetPath(null));
    }
}
