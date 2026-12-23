using System.Text.Json.Serialization;
using Cadence.Core.Model;

namespace Cadence.Core.Storage;

/// <summary>data.json's header. Written first so it can be read on its own.</summary>
public sealed class DataHeader
{
    public int SchemaVersion { get; set; }
    public long Revision { get; set; }
    public long ParentRevision { get; set; }
    public Guid WrittenBy { get; set; }
    public string WrittenByName { get; set; } = "";
    public DateTimeOffset WrittenAt { get; set; }
    /// <summary>Lower-case hex SHA-256 of the payload bytes as written.</summary>
    public string ContentHash { get; set; } = "";
    /// <summary>The revisions this one builds on, newest last (see <see cref="DataStore"/> for the trimming rule).</summary>
    public List<LineageEntry> Lineage { get; set; } = [];

    public bool SameVersion(DataHeader? other) =>
        other is not null && other.Revision == Revision && other.ContentHash == ContentHash;

    public bool Contains(DataHeader version) =>
        Lineage.Exists(e => e.Revision == version.Revision && e.Hash == version.ContentHash);
}

public sealed record LineageEntry(long Revision, Guid MachineId, string Hash);

public sealed class DataFile
{
    public DataHeader Header { get; set; } = new();
    public DataPayload Payload { get; set; } = new();
}

/// <summary>data.json, snapshots and last-written.json are unreadable, or written by a newer app version.</summary>
public sealed class DataFileException(string message, Exception? inner = null, bool newerVersion = false) : Exception(message, inner)
{
    /// <summary>Written by a newer app version: update the app; don't restore an older copy over it.</summary>
    public bool NewerVersion { get; } = newerVersion;
}

#if DEBUG
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, WriteIndented = true)]
#else
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
#endif
[JsonSerializable(typeof(DataFile))]
internal sealed partial class DataJsonContext : JsonSerializerContext;
