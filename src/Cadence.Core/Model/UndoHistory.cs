using System.Buffers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Cadence.Core.Storage;

namespace Cadence.Core.Model;

/// <summary>
/// Undo and redo. Edits change the payload in place, so a step isn't recorded by the
/// edit itself: after each change, <see cref="Record"/> compares the payload with how it was after the previous one and
/// keeps the old values of the fields that differ. Undoing puts only those back, so whatever changed since without
/// being a step (the timer, its sessions) stays.
/// </summary>
/// <remarks>
/// Never part of a step: the timer, the session a stopping timer logs, settings, whether a group is collapsed,
/// NeedsReview and UpdatedAt. Entities touched by undo are replaced by new objects, as after a reload: keep ids.
/// </remarks>
public sealed class UndoHistory
{
    private const int Cap = 200;
    /// <summary>Changes with the same merge key (typing in one field) are one step until there's a pause this long.</summary>
    private static readonly TimeSpan MergePause = TimeSpan.FromSeconds(5);
    private static readonly HashSet<string> Untracked = ["updatedAt", "isCollapsed", "sessions"];

    private static readonly Table[] Tables =
    [
        new Table<Project>(d => d.Projects, e => e.Id, DataJsonContext.Default.Project),
        new Table<Epic>(d => d.Epics, e => e.Id, DataJsonContext.Default.Epic),
        new Table<Sprint>(d => d.Sprints, e => e.Id, DataJsonContext.Default.Sprint),
        new Table<TaskItem>(d => d.Tasks, e => e.Id, DataJsonContext.Default.TaskItem),
        new Table<Document>(d => d.Documents, e => e.Id, DataJsonContext.Default.Document),
        new Table<Launcher>(d => d.Launchers, e => e.Id, DataJsonContext.Default.Launcher),
    ];

    private readonly List<Step> _undo = [];
    private readonly List<Step> _redo = [];
    /// <summary>Every entity as it was after the last change, as JSON.</summary>
    private readonly Dictionary<Guid, Saved> _last = [];
    private readonly ArrayBufferWriter<byte> _buffer = new(4096);
    /// <summary>The timer as it was after the last change: the session it leaves behind isn't an edit.</summary>
    private (Guid Task, DateTimeOffset Start)? _timer;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Other data was loaded: forgets all steps.</summary>
    public void Reset(DataPayload data)
    {
        _undo.Clear();
        _redo.Clear();
        _last.Clear();
        Compare(data);
    }

    /// <summary>
    /// Call after every change. True if it became a step (or part of the last one). False if nothing that counts
    /// changed, or with <paramref name="isStep"/> false: a change the user can't undo, like the timer.
    /// </summary>
    public bool Record(DataPayload data, DateTimeOffset now, bool isStep = true, string? mergeKey = null)
    {
        var changes = Compare(data);
        if (!isStep || changes.Count == 0) return false;
        _redo.Clear();
        if (mergeKey is not null && _undo is [.., var last] && last.MergeKey == mergeKey && now - last.At < MergePause)
        {
            last.Merge(changes);
            last.At = now;
            return true;
        }
        _undo.Add(new Step(changes) { MergeKey = mergeKey, At = now });
        if (_undo.Count > Cap) _undo.RemoveAt(0);
        return true;
    }

    /// <summary>
    /// Undoes the last step. False when there was none, or when it can't be undone because that would throw away tracked
    /// time; <paramref name="blockedBy"/> is then the title of that task.
    /// </summary>
    public bool Undo(DataPayload data, DateTimeOffset now, out string? blockedBy)
    {
        blockedBy = null;
        while (_undo is [.., var step])
        {
            blockedBy = LosesTime(data, step);
            if (blockedBy is not null) return false;
            _undo.RemoveAt(_undo.Count - 1);
            if (Apply(data, step, now) is not { } back) continue; // it changed nothing (typed, and typed back): take the next
            _redo.Add(back);
            return true;
        }
        return false;
    }

    public bool Redo(DataPayload data, DateTimeOffset now)
    {
        while (_redo is [.., var step])
        {
            _redo.RemoveAt(_redo.Count - 1);
            if (Apply(data, step, now) is not { } back) continue;
            _undo.Add(back);
            return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- comparing

    /// <summary>What it takes to get back from the payload to how it was at the last call.</summary>
    private List<Change> Compare(DataPayload data)
    {
        var changes = new List<Change>();
        var seen = new HashSet<Guid>(_last.Count);
        using var writer = new Utf8JsonWriter(_buffer);
        foreach (var table in Tables)
        {
            var count = table.Count(data);
            for (var i = 0; i < count; i++)
            {
                var id = table.Id(data, i);
                _buffer.ResetWrittenCount();
                writer.Reset();
                table.Write(writer, data, i);
                writer.Flush();
                seen.Add(id);
                if (!_last.TryGetValue(id, out var old)) changes.Add(new Change(table, id) { Remove = true });
                else if (old.Json.AsSpan().SequenceEqual(_buffer.WrittenSpan))
                {
                    old.Index = i;
                    continue;
                }
                else if (Difference(table, id, Parse(old.Json), Parse(_buffer.WrittenSpan)) is { } change) changes.Add(change);
                _last[id] = new Saved(table, i, _buffer.WrittenSpan.ToArray());
            }
        }
        foreach (var (id, old) in _last.Where(e => !seen.Contains(e.Key)).OrderBy(e => e.Value.Index).ToList())
        {
            changes.Add(new Change(old.Table, id) { Restore = Parse(old.Json), Index = old.Index });
            _last.Remove(id);
        }
        _timer = data.Timer is { } timer ? (timer.TaskId, timer.StartedAt) : null;
        return changes;
    }

    private Change? Difference(Table table, Guid id, JsonObject before, JsonObject after)
    {
        var change = new Change(table, id);
        foreach (var name in Names(before, after))
            if (!JsonNode.DeepEquals(before[name], after[name])) change.Fields[name] = before[name]?.DeepClone();

        // Sessions one by one: the timer may add another before this is undone.
        var (old, current) = (Sessions(before), Sessions(after));
        foreach (var (session, json) in old)
            if (!current.TryGetValue(session, out var now) || !SameTimes(json, now)) change.Sessions[session] = (JsonObject)json.DeepClone();
        foreach (var (session, json) in current)
            if (!old.ContainsKey(session) && !(_timer is { } timer && timer.Task == id && json["start"]!.GetValue<DateTimeOffset>() == timer.Start))
                change.Sessions[session] = null;
        return change.Fields.Count + change.Sessions.Count > 0 ? change : null;

        static bool SameTimes(JsonObject a, JsonObject b) => JsonNode.DeepEquals(a["start"], b["start"]) && JsonNode.DeepEquals(a["end"], b["end"]);
    }

    private static IEnumerable<string> Names(JsonObject a, JsonObject b) =>
        a.Select(p => p.Key).Union(b.Select(p => p.Key)).Where(n => !Untracked.Contains(n));

    private static Dictionary<Guid, JsonObject> Sessions(JsonObject task) =>
        task["sessions"] is JsonArray list ? list.ToDictionary(s => s!["id"]!.GetValue<Guid>(), s => s!.AsObject()) : [];

    private static JsonObject Parse(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json);
        return JsonNode.Parse(ref reader)!.AsObject();
    }

    // ---------------------------------------------------------------- applying

    /// <summary>The title of a task with tracked time (or the running timer) that undoing would delete, or turn into a quick item.</summary>
    private static string? LosesTime(DataPayload data, Step step)
    {
        foreach (var change in step.Changes)
            if ((change.Remove || (change.Fields.TryGetValue("kind", out var kind) && (string?)kind != nameof(TaskKind.Project)))
                && data.Tasks.Find(t => t.Id == change.Id) is { } task && (task.Sessions.Count > 0 || data.Timer?.TaskId == task.Id)) return task.Title;
        return null;
    }

    /// <summary>Applies a step and returns the one that takes it back; null if everything was like that already.</summary>
    private Step? Apply(DataPayload data, Step step, DateTimeOffset now)
    {
        // Before its task goes, so the time is part of what redo or undo brings back.
        if (data.Timer is { } timer && step.Changes.Exists(c => c.Remove && c.Id == timer.TaskId)) TaskTimer.Stop(data, now, SessionEndReason.Manual);

        var back = new List<Change>();
        var positions = step.Changes.ConvertAll(c => c.Table.IndexOf(data, c.Id)); // before anything moves
        for (var i = 0; i < step.Changes.Count; i++)
        {
            var change = step.Changes[i];
            var at = change.Table.IndexOf(data, change.Id);
            if (change.Restore is { } json)
            {
                if (at >= 0) continue;
                change.Table.Insert(data, change.Index, json);
                back.Add(new Change(change.Table, change.Id) { Remove = true });
            }
            else if (at < 0) continue;
            else if (change.Remove)
            {
                back.Add(new Change(change.Table, change.Id) { Restore = change.Table.ToJson(data, at), Index = positions[i] });
                change.Table.RemoveAt(data, at);
            }
            else
            {
                var entity = change.Table.ToJson(data, at);
                if (Set(entity, change) is not { } inverse) continue;
                if (entity.ContainsKey("updatedAt")) entity["updatedAt"] = JsonValue.Create(now);
                change.Table.Replace(data, at, entity);
                back.Add(inverse);
            }
        }
        back.Sort((a, b) => a.Index.CompareTo(b.Index)); // so entities go back in where they were

        // Done again by undo or redo: like any other way of finishing a task.
        if (data.Timer is { } running && data.Tasks.Find(t => t.Id == running.TaskId) is { Status: TaskItemStatus.Done })
            TaskTimer.Stop(data, now, SessionEndReason.Manual);
        Compare(data);
        return back.Count > 0 ? new Step(back) : null;
    }

    private static Change? Set(JsonObject entity, Change change)
    {
        var inverse = new Change(change.Table, change.Id);
        foreach (var (name, value) in change.Fields)
        {
            if (JsonNode.DeepEquals(entity[name], value)) continue;
            inverse.Fields[name] = entity[name]?.DeepClone();
            if (value is null) entity.Remove(name);
            else entity[name] = value.DeepClone();
        }
        foreach (var (id, value) in change.Sessions)
        {
            var list = entity["sessions"]!.AsArray();
            var current = list.FirstOrDefault(s => s!["id"]!.GetValue<Guid>() == id);
            if (current is null && value is null) continue;
            inverse.Sessions[id] = (JsonObject?)current?.DeepClone();
            if (current is not null) list.Remove(current);
            if (value is not null) list.Add((JsonNode)value.DeepClone());
        }
        return inverse.Fields.Count + inverse.Sessions.Count > 0 ? inverse : null;
    }

    // ---------------------------------------------------------------- types

    private sealed class Saved(Table table, int index, byte[] json)
    {
        public Table Table { get; } = table;
        public int Index { get; set; } = index;
        public byte[] Json { get; } = json;
    }

    /// <summary>What to do to one entity: put it back, remove it, or give fields and sessions another value (null: none).</summary>
    private sealed class Change(Table table, Guid id)
    {
        public Table Table { get; } = table;
        public Guid Id { get; } = id;
        public bool Remove { get; init; }
        public JsonObject? Restore { get; init; }
        /// <summary>For Restore: its place in the list, which decides between equal sort orders.</summary>
        public int Index { get; init; }
        public Dictionary<string, JsonNode?> Fields { get; } = [];
        public Dictionary<Guid, JsonObject?> Sessions { get; } = [];
    }

    private sealed class Step(List<Change> changes)
    {
        public List<Change> Changes { get; } = changes;
        public string? MergeKey { get; init; }
        public DateTimeOffset At { get; set; }

        /// <summary>Adds later changes: the oldest value of each field stays.</summary>
        public void Merge(List<Change> later)
        {
            foreach (var change in later)
            {
                if (Changes.Find(c => c.Id == change.Id) is not { } mine) { Changes.Add(change); continue; }
                foreach (var (name, value) in change.Fields) mine.Fields.TryAdd(name, value);
                foreach (var (id, value) in change.Sessions) mine.Sessions.TryAdd(id, value);
            }
        }
    }

    /// <summary>One of the payload's lists.</summary>
    private abstract class Table
    {
        public abstract int Count(DataPayload data);
        public abstract Guid Id(DataPayload data, int index);
        public abstract int IndexOf(DataPayload data, Guid id);
        public abstract void Write(Utf8JsonWriter writer, DataPayload data, int index);
        public abstract JsonObject ToJson(DataPayload data, int index);
        public abstract void Insert(DataPayload data, int index, JsonObject json);
        public abstract void Replace(DataPayload data, int index, JsonObject json);
        public abstract void RemoveAt(DataPayload data, int index);
    }

    private sealed class Table<T>(Func<DataPayload, List<T>> list, Func<T, Guid> id, JsonTypeInfo<T> type) : Table
    {
        public override int Count(DataPayload data) => list(data).Count;
        public override Guid Id(DataPayload data, int index) => id(list(data)[index]);
        public override int IndexOf(DataPayload data, Guid wanted) => list(data).FindIndex(e => id(e) == wanted);
        public override void Write(Utf8JsonWriter writer, DataPayload data, int index) => JsonSerializer.Serialize(writer, list(data)[index], type);
        public override JsonObject ToJson(DataPayload data, int index) => JsonSerializer.SerializeToNode(list(data)[index], type)!.AsObject();
        public override void Insert(DataPayload data, int index, JsonObject json) => list(data).Insert(Math.Min(index, list(data).Count), json.Deserialize(type)!);
        public override void Replace(DataPayload data, int index, JsonObject json) => list(data)[index] = json.Deserialize(type)!;
        public override void RemoveAt(DataPayload data, int index) => list(data).RemoveAt(index);
    }
}
