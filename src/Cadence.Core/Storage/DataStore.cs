using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Cadence.Core.Logging;
using Cadence.Core.Model;

namespace Cadence.Core.Storage;

public enum SaveResult
{
    Saved,
    /// <summary>data.json changed on disk since it was loaded; nothing was written.</summary>
    ExternalChange,
    /// <summary>data.json's header can't be read right now (e.g. a sync client is writing it); try again later.</summary>
    Unreadable,
}

/// <summary>This machine's last save isn't part of the current data. Current is null if data.json is gone.</summary>
public sealed record Divergence(DataHeader Mine, DataHeader? Current);

public sealed record SnapshotInfo(string Path, DateTimeOffset TakenAt, string Reason);

/// <summary>
/// data.json in the data folder plus this machine's last-written.json and snapshots.
/// Only the writer process saves. Not thread-safe: use it from one thread.
/// </summary>
/// <remarks>
/// Lineage rule: consecutive saves by the same machine replace that machine's previous entry, so the lineage
/// holds one entry per writing session (the last revision before the other machine took over), capped at 50.
/// A machine's last save is always the last entry of its run, so the divergence check keeps working however
/// many times the other machine saves in a row.
/// </remarks>
public sealed class DataStore(string dataFolder, string localRoot, Guid machineId, string machineName, TimeProvider? clock = null)
{
    /// <summary>
    /// Raise it when an older version would lose something by saving: it refuses newer files instead.
    /// 2: documents, and images in descriptions.
    /// </summary>
    public const int SchemaVersion = 2;
    public const int LineageCap = 50;
    public const int KeepLatestSnapshots = 48;
    public const int KeepDailySnapshotDays = 30;
    public static readonly TimeSpan SnapshotInterval = TimeSpan.FromMinutes(30);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private bool _snapshotBeforeNextSave = true;
    private readonly HashSet<string> _foundAssets = [];

    public string DataFolder { get; } = dataFolder;
    public string DataPath => Path.Combine(DataFolder, "data.json");
    public string AssetsFolder => Path.Combine(DataFolder, "assets");
    public string LastWrittenPath => Path.Combine(localRoot, "last-written.json");
    public string SnapshotsFolder => Path.Combine(localRoot, "snapshots");
    private string TempPath => Path.Combine(DataFolder, ".data.json.tmp");

    /// <summary>Header of the version in memory (last loaded or saved); null if there was no data.json.</summary>
    public DataHeader? Loaded { get; private set; }

    /// <summary>Reads data.json, or returns an empty payload if there is none. Throws <see cref="DataFileException"/>.</summary>
    /// <param name="snapshotFirst">False for the Tray's small writes: only the 30-minute rule applies to the next save.</param>
    public DataPayload Load(bool snapshotFirst = true)
    {
        _snapshotBeforeNextSave = snapshotFirst;
        DataFile file;
        try { file = ReadFile(DataPath); }
        catch (FileNotFoundException) { Loaded = null; return new DataPayload(); }
        catch (DirectoryNotFoundException) { Loaded = null; return new DataPayload(); }
        Loaded = file.Header;
        foreach (var error in DataRules.Validate(file.Payload)) Log.Error($"data: {error}");
        return file.Payload;
    }

    /// <summary>
    /// Saves as a new revision, unless data.json changed on disk since it was loaded. Takes a snapshot of the
    /// current file first on the first save after loading and every 30 minutes.
    /// </summary>
    public SaveResult Save(DataPayload payload)
    {
        DataHeader? disk;
        try { disk = ReadHeader(DataPath); }
        catch (Exception e) when (e is DataFileException or IOException or UnauthorizedAccessException)
        {
            Log.Error("save: data.json is unreadable right now", e);
            return SaveResult.Unreadable;
        }
        // Missing file (first save, or removed by a sync client): write ours rather than lose it.
        if (disk is not null && !disk.SameVersion(Loaded)) return SaveResult.ExternalChange;

        if (_snapshotBeforeNextSave || NewestSnapshotAt() < _clock.GetUtcNow() - SnapshotInterval) TakeSnapshot("auto");
        Write(payload, disk ?? Loaded);
        return SaveResult.Saved;
    }

    /// <summary>
    /// Writes the payload as a new revision on top of whatever data.json holds now (Keep mine, Restore mine,
    /// snapshot restores). The current file goes to a snapshot first. If data.json is unreadable, the new
    /// revision follows <paramref name="fallbackParent"/>.
    /// </summary>
    public void SaveOnTop(DataPayload payload, string snapshotReason, DataHeader? fallbackParent = null)
    {
        DataHeader? disk;
        try { disk = ReadHeader(DataPath); }
        catch (DataFileException e) when (!e.NewerVersion) { disk = null; } // never over what a newer app version wrote
        TakeSnapshot(snapshotReason);
        Write(payload, disk ?? fallbackParent ?? Loaded);
    }

    /// <summary>The on-disk header if data.json changed since it was loaded or saved; null if unchanged, missing or unreadable right now.</summary>
    public DataHeader? ChangedOnDisk()
    {
        try
        {
            var disk = ReadHeader(DataPath);
            return disk is null || disk.SameVersion(Loaded) ? null : disk;
        }
        catch (Exception e) when (e is DataFileException or IOException or UnauthorizedAccessException)
        {
            Log.Error("check: data.json is unreadable right now", e);
            return null;
        }
    }

    /// <summary>
    /// Divergence check: this machine's last save (last-written.json) is not in the
    /// loaded data's lineage, so a version that didn't build on it replaced it. Call right after <see cref="Load"/>.
    /// </summary>
    public Divergence? CheckDivergence()
    {
        DataHeader? mine;
        try { mine = ReadHeader(LastWrittenPath); }
        catch (Exception e) when (e is DataFileException or IOException or UnauthorizedAccessException)
        {
            Log.Error("last-written.json is unreadable; skipping the divergence check", e);
            return null;
        }
        if (mine is null || Loaded?.Contains(mine) == true) return null;
        return new Divergence(mine, Loaded);
    }

    /// <summary>"Use current data": this machine's last save goes to a snapshot and stops counting as ours.</summary>
    public void DiscardMine()
    {
        SnapshotFile(LastWrittenPath, "mine-not-used", move: true);
    }

    /// <summary>"Restore mine": the current data goes to a snapshot and this machine's last save is written on top.</summary>
    public DataPayload RestoreMine()
    {
        var mine = ReadFile(LastWrittenPath);
        SaveOnTop(mine.Payload, "before-restore-mine", mine.Header);
        return mine.Payload;
    }

    /// <summary>The data folder changed: last-written.json belonged to the old one.</summary>
    public void ForgetLastWritten() => File.Delete(LastWrittenPath);

    // ---------------------------------------------------------------- assets

    /// <summary>
    /// Stores an image in assets/ under its content hash and returns the file name. Assets are
    /// immutable, so the same image is stored once.
    /// </summary>
    public string AddAsset(byte[] bytes, string extension)
    {
        var name = Convert.ToHexStringLower(SHA256.HashData(bytes)) + extension;
        var path = Path.Combine(AssetsFolder, name);
        if (File.Exists(path)) return name;
        Directory.CreateDirectory(AssetsFolder);
        var temp = path + ".tmp"; // so a sync client or a crash never leaves half an image under the final name
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, path, overwrite: true);
        return name;
    }

    /// <summary>
    /// The full path of an asset, or null if there is none or its file isn't here (yet). Asked for every image at every
    /// change, and the folder may be a cloud drive, so a file that was found isn't looked for again: assets never change.
    /// </summary>
    public string? AssetPath(string? name)
    {
        if (string.IsNullOrEmpty(name) || Path.GetFileName(name) != name) return null;
        var path = Path.Combine(AssetsFolder, name);
        if (_foundAssets.Contains(name)) return path;
        if (!File.Exists(path)) return null;
        _foundAssets.Add(name);
        return path;
    }

    // ---------------------------------------------------------------- conflict copies

    /// <summary>data*.json files other than data.json, e.g. "data (1).json" left by a sync client.</summary>
    public List<string> FindConflictCopies() => Directory.Exists(DataFolder)
        ? Directory.EnumerateFiles(DataFolder, "data*.json")
            .Where(p => !Path.GetFileName(p).Equals("data.json", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase).ToList()
        : [];

    /// <summary>Moves a conflict copy out of the data folder into the snapshots.</summary>
    public SnapshotInfo DismissConflictCopy(string path) => SnapshotFile(path, "conflict-copy", move: true)!;

    // ---------------------------------------------------------------- snapshots

    /// <summary>Copies the current data.json to the snapshots; null if there is none.</summary>
    public SnapshotInfo? TakeSnapshot(string reason) => SnapshotFile(DataPath, reason, move: false);

    /// <summary>Snapshots an in-memory payload (e.g. unsaved changes before "Load theirs").</summary>
    public SnapshotInfo SnapshotPayload(DataPayload payload, string reason)
    {
        var payloadBytes = SerializePayload(payload);
        var header = NewHeader(payloadBytes, Loaded?.Revision ?? 0, Loaded?.ParentRevision ?? 0, Loaded?.Lineage ?? []);
        var info = NewSnapshot(reason);
        File.WriteAllBytes(info.Path, Compose(header, payloadBytes));
        PruneSnapshots();
        return info;
    }

    /// <summary>Snapshots, newest first.</summary>
    public List<SnapshotInfo> ListSnapshots()
    {
        if (!Directory.Exists(SnapshotsFolder)) return [];
        var list = new List<SnapshotInfo>();
        foreach (var path in Directory.EnumerateFiles(SnapshotsFolder, "*.json"))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            var split = name.IndexOf('_');
            if (split > 0 && DateTimeOffset.TryParseExact(name[..split], "yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at))
                list.Add(new SnapshotInfo(path, at, name[(split + 1)..]));
        }
        return [.. list.OrderByDescending(s => s.TakenAt)];
    }

    /// <summary>Retention: the newest 48, plus the newest of each local day for 30 days.</summary>
    public static List<SnapshotInfo> SelectExpired(IEnumerable<SnapshotInfo> snapshots, DateTimeOffset now, TimeZoneInfo zone)
    {
        var newestFirst = snapshots.OrderByDescending(s => s.TakenAt).ToList();
        var keep = newestFirst.Take(KeepLatestSnapshots).ToHashSet();
        var cutoff = now - TimeSpan.FromDays(KeepDailySnapshotDays);
        foreach (var day in newestFirst.Where(s => s.TakenAt >= cutoff)
                     .GroupBy(s => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(s.TakenAt, zone).DateTime)))
            keep.Add(day.First());
        return [.. newestFirst.Where(s => !keep.Contains(s))];
    }

    private void PruneSnapshots()
    {
        foreach (var expired in SelectExpired(ListSnapshots(), _clock.GetUtcNow(), _clock.LocalTimeZone))
        {
            try { File.Delete(expired.Path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error($"could not delete snapshot {expired.Path}", e); }
        }
    }

    private DateTimeOffset NewestSnapshotAt() => ListSnapshots() is [var newest, ..] ? newest.TakenAt : DateTimeOffset.MinValue;

    private SnapshotInfo NewSnapshot(string reason)
    {
        Directory.CreateDirectory(SnapshotsFolder);
        var at = _clock.GetUtcNow().ToUniversalTime();
        string path;
        while (File.Exists(path = Path.Combine(SnapshotsFolder, $"{at:yyyyMMdd'T'HHmmssfff'Z'}_{reason}.json"))) at = at.AddMilliseconds(1);
        return new SnapshotInfo(path, at, reason);
    }

    private SnapshotInfo? SnapshotFile(string source, string reason, bool move)
    {
        if (!File.Exists(source)) return null;
        var info = NewSnapshot(reason);
        if (move) File.Move(source, info.Path);
        else File.Copy(source, info.Path);
        PruneSnapshots();
        return info;
    }

    // ---------------------------------------------------------------- reading and writing

    /// <summary>Reads a whole data file (data.json, a snapshot, last-written.json, a conflict copy).</summary>
    public static DataFile ReadFile(string path)
    {
        byte[] bytes;
        using (var stream = OpenShared(path))
        {
            bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
        }
        DataFile? file;
        try { file = JsonSerializer.Deserialize(SkipBom(bytes), DataJsonContext.Default.DataFile); }
        catch (JsonException e) { throw new DataFileException($"{Path.GetFileName(path)} can't be read: {e.Message}", e); }
        if (file is null) throw new DataFileException($"{Path.GetFileName(path)} is empty");
        CheckSchema(file.Header, path);
        // Migrations from older schema versions go here, one explicit step per version. 1 → 2 only
        // added the list of documents, which is empty when it isn't in the file.
        return file;
    }

    /// <summary>Reads only the header, stopping after it (cheap change checks). Null if the file doesn't exist.</summary>
    public static DataHeader? ReadHeader(string path)
    {
        FileStream stream;
        try { stream = OpenShared(path); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
        using (stream)
        {
            var buffer = new byte[16 * 1024];
            var length = 0;
            while (true)
            {
                if (length == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
                var read = stream.Read(buffer, length, buffer.Length - length);
                length += read;
                if (TryParseHeader(SkipBom(buffer.AsSpan(0, length)), read == 0, path, out var header))
                {
                    if (header is null) throw new DataFileException($"{Path.GetFileName(path)} has no header");
                    CheckSchema(header, path);
                    return header;
                }
                if (read == 0) throw new DataFileException($"{Path.GetFileName(path)} is incomplete");
            }
        }
    }

    /// <summary>True when the buffer held enough to decide; header is null if the object has no "header".</summary>
    private static bool TryParseHeader(ReadOnlySpan<byte> data, bool isFinal, string path, out DataHeader? header)
    {
        header = null;
        var reader = new Utf8JsonReader(data, isFinal, default);
        try
        {
            if (!reader.Read()) return false;
            if (reader.TokenType != JsonTokenType.StartObject) throw new DataFileException($"{Path.GetFileName(path)} is not a data file");
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject) return true;
                var isHeader = reader.ValueTextEquals("header"u8);
                if (!reader.Read()) return false;
                var value = reader;
                if (!reader.TrySkip()) return false;
                if (isHeader)
                {
                    header = JsonSerializer.Deserialize(ref value, DataJsonContext.Default.DataHeader);
                    return true;
                }
            }
            return false;
        }
        catch (JsonException e) { throw new DataFileException($"{Path.GetFileName(path)} can't be read: {e.Message}", e); }
    }

    private static void CheckSchema(DataHeader header, string path)
    {
        if (header.SchemaVersion < 1) throw new DataFileException($"{Path.GetFileName(path)} is not a data file");
        if (header.SchemaVersion > SchemaVersion)
            throw new DataFileException($"{Path.GetFileName(path)} was written by a newer version of the app (schema {header.SchemaVersion})", newerVersion: true);
    }

    private void Write(DataPayload payload, DataHeader? parent)
    {
        var payloadBytes = SerializePayload(payload);
        var revision = (parent?.Revision ?? 0) + 1;
        var header = NewHeader(payloadBytes, revision, parent?.Revision ?? 0, parent?.Lineage ?? []);
        if (header.Lineage is [.., var last] && last.MachineId == machineId) header.Lineage.RemoveAt(header.Lineage.Count - 1);
        header.Lineage.Add(new LineageEntry(revision, machineId, header.ContentHash));
        if (header.Lineage.Count > LineageCap) header.Lineage.RemoveRange(0, header.Lineage.Count - LineageCap);

        var bytes = Compose(header, payloadBytes);
        Directory.CreateDirectory(DataFolder);
        WriteAtomic(DataPath, TempPath, bytes);
        Loaded = header;
        _snapshotBeforeNextSave = false;
        try
        {
            Directory.CreateDirectory(localRoot);
            WriteAtomic(LastWrittenPath, LastWrittenPath + ".tmp", bytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("could not write last-written.json", e); }
    }

    private DataHeader NewHeader(byte[] payloadBytes, long revision, long parentRevision, List<LineageEntry> lineage) => new()
    {
        SchemaVersion = SchemaVersion,
        Revision = revision,
        ParentRevision = parentRevision,
        WrittenBy = machineId,
        WrittenByName = machineName,
        WrittenAt = _clock.GetUtcNow().ToUniversalTime(),
        ContentHash = Convert.ToHexStringLower(SHA256.HashData(payloadBytes)),
        Lineage = [.. lineage],
    };

    private static byte[] SerializePayload(DataPayload payload) =>
        JsonSerializer.SerializeToUtf8Bytes(payload, DataJsonContext.Default.DataPayload);

    /// <summary>{"header":…,"payload":…}, with the payload bytes exactly as hashed.</summary>
    private static byte[] Compose(DataHeader header, byte[] payloadBytes)
    {
        var buffer = new ArrayBufferWriter<byte>(payloadBytes.Length + 8 * 1024);
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = DataJsonContext.Default.Options.WriteIndented }))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("header"u8);
            JsonSerializer.Serialize(writer, header, DataJsonContext.Default.DataHeader);
            writer.WritePropertyName("payload"u8);
            writer.WriteRawValue(payloadBytes, skipInputValidation: true);
            writer.WriteEndObject();
        }
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Writes a temp file, flushes it to disk, then replaces the target in one rename.</summary>
    private static void WriteAtomic(string path, string temp, byte[] bytes)
    {
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        // A sync client may hold the target open for a moment; retry briefly before giving up.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temp, path, overwrite: true);
                return;
            }
            catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && attempt < 5)
            {
                Thread.Sleep(100 * attempt);
            }
        }
    }

    private static FileStream OpenShared(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static ReadOnlySpan<byte> SkipBom(ReadOnlySpan<byte> data) =>
        data.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? data[3..] : data;
}
