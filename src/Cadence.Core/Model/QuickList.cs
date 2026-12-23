using System.Globalization;
using System.Text.RegularExpressions;

namespace Cadence.Core.Model;

/// <summary>
/// The day lists of This week: quick items and groups (toggle lists) on a day. A container is a day's
/// top level or a group; within one, rows with a start time come first (by time), then untimed rows by SortOrder.
/// Children carry their group's day.
/// </summary>
public static partial class QuickList
{
    [GeneratedRegex(@"^\s*(\d{1,2})[:.](\d{2})\s+(\S.*)$")]
    private static partial Regex LeadingTime();

    /// <summary><c>10:00 Working</c>, <c>9:30 Gym</c>, <c>14.00 Call</c> → start time plus title; otherwise just a title.</summary>
    public static (TimeOnly? Time, string Title) ParseEntry(string text)
    {
        var m = LeadingTime().Match(text);
        if (m.Success && int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) is var h and < 24
            && int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) is var min and < 60)
            return (new TimeOnly(h, min), m.Groups[3].Value.Trim());
        return (null, text.Trim());
    }

    public static string FormatTime(TimeOnly time) => time.ToString("H:mm", CultureInfo.InvariantCulture);

    /// <summary>The text an inline edit starts from; <see cref="SetText"/> parses it back.</summary>
    public static string FormatEntry(TaskItem item) =>
        item.StartTime is { } t ? $"{FormatTime(t)} {item.Title}" : item.Title;

    public static IEnumerable<TaskItem> Ordered(IEnumerable<TaskItem> items) =>
        items.OrderBy(t => t.StartTime is null).ThenBy(t => t.StartTime).ThenBy(t => t.SortOrder);

    /// <summary>A day's top-level rows (items and groups), in display order.</summary>
    public static List<TaskItem> TopLevel(DataPayload data, DateOnly day) =>
        [.. Ordered(data.Tasks.Where(t => t.Kind != TaskKind.Project && t.ParentId is null && t.ScheduledDate == day))];

    public static List<TaskItem> Children(DataPayload data, TaskItem group) =>
        [.. Ordered(data.Tasks.Where(t => t.ParentId == group.Id))];

    /// <summary>Adds a quick item at the end of a day (or group). Null when the text is blank.</summary>
    public static TaskItem? Add(DataPayload data, DateOnly day, TaskItem? group, string text, DateTimeOffset now)
    {
        var (time, title) = ParseEntry(text);
        if (title.Length == 0) return null;
        var siblings = group is null ? TopLevel(data, day) : Children(data, group);
        var item = new TaskItem
        {
            Kind = TaskKind.Quick,
            Title = title,
            StartTime = time,
            ParentId = group?.Id,
            ScheduledDate = group?.ScheduledDate ?? day,
            SortOrder = siblings.Count == 0 ? 0 : siblings.Max(t => t.SortOrder) + 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
        data.Tasks.Add(item);
        return item;
    }

    /// <summary>Inline edit: a leading time sets the start time, the rest is the title. False (no change) when blank.</summary>
    public static bool SetText(TaskItem item, string text, DateTimeOffset now)
    {
        var (time, title) = ParseEntry(text);
        if (title.Length == 0) return false;
        if (title == item.Title && time == item.StartTime) return true;
        item.Title = title;
        item.StartTime = time;
        item.UpdatedAt = now;
        return true;
    }

    public static void SetStartTime(TaskItem item, TimeOnly? time, DateTimeOffset now)
    {
        item.StartTime = time;
        item.UpdatedAt = now;
    }

    public static void SetChecked(TaskItem item, bool done, DateTimeOffset now)
    {
        if (item.Kind != TaskKind.Quick) throw new InvalidOperationException("only quick items have a checkbox");
        item.CompletedAt = done ? item.CompletedAt ?? now : null;
        item.UpdatedAt = now;
    }

    public static void SetCollapsed(TaskItem group, bool collapsed, DateTimeOffset now)
    {
        group.IsCollapsed = collapsed;
        group.UpdatedAt = now;
    }

    /// <summary>Removes an item, or a group with its children.</summary>
    public static void Delete(DataPayload data, TaskItem item) =>
        data.Tasks.RemoveAll(t => t == item || (item.Kind == TaskKind.Group && t.ParentId == item.Id));

    /// <summary>The group becomes a plain quick item again; its children follow it on the top level.</summary>
    public static void Ungroup(DataPayload data, TaskItem group, DateTimeOffset now)
    {
        if (group.Kind != TaskKind.Group) throw new InvalidOperationException("not a group");
        var at = TopLevel(data, group.ScheduledDate!.Value).IndexOf(group) + 1;
        var children = Children(data, group);
        group.Kind = TaskKind.Quick;
        group.IsCollapsed = false;
        group.UpdatedAt = now;
        foreach (var child in children) Move(data, child, group.ScheduledDate.Value, null, at++, now);
    }

    /// <summary>
    /// Puts an item at <paramref name="index"/> of a day's top level (group null) or of a group, counted in display
    /// order without the item itself. The container is renumbered. A group's children move to the new day with it.
    /// Timed rows stay sorted by time wherever they are dropped.
    /// </summary>
    public static void Move(DataPayload data, TaskItem item, DateOnly day, TaskItem? group, int index, DateTimeOffset now)
    {
        if (item.Kind == TaskKind.Group && group is not null) throw new InvalidOperationException("groups can't be nested");
        if (group is not null) day = group.ScheduledDate!.Value;
        if (item.ParentId != group?.Id) DataRules.SetGroup(item, group, now);
        item.ScheduledDate = day;
        item.UpdatedAt = now;
        if (item.Kind == TaskKind.Group)
            foreach (var child in data.Tasks.Where(t => t.ParentId == item.Id)) child.ScheduledDate = day;

        var siblings = (group is null ? TopLevel(data, day) : Children(data, group)).Where(t => t != item).ToList();
        siblings.Insert(Math.Clamp(index, 0, siblings.Count), item);
        for (var i = 0; i < siblings.Count; i++) siblings[i].SortOrder = i;
    }

    /// <summary>An unchecked item, or a group with unchecked children, on a day before today.</summary>
    public static bool IsOverdue(DataPayload data, TaskItem item, DateOnly today) =>
        item.ScheduledDate < today && item.Kind switch
        {
            TaskKind.Quick => item.CompletedAt is null,
            TaskKind.Group => data.Tasks.Any(t => t.ParentId == item.Id && t.CompletedAt is null),
            _ => false,
        };

    /// <summary>Overdue top-level rows on days before <paramref name="before"/>, oldest first.</summary>
    public static List<TaskItem> Overdue(DataPayload data, DateOnly before, DateOnly today) =>
        [.. data.Tasks
            .Where(t => t.Kind != TaskKind.Project && t.ParentId is null && t.ScheduledDate < before && IsOverdue(data, t, today))
            .OrderBy(t => t.ScheduledDate).ThenBy(t => t.StartTime is null).ThenBy(t => t.StartTime).ThenBy(t => t.SortOrder)];
}
