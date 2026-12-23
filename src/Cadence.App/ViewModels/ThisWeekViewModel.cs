using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cadence.Core.Dates;
using Cadence.Core.Model;
using Cadence.Services;

namespace Cadence.ViewModels;

public enum QuickRowKind { Item, Group, GroupAdd }

/// <summary>
/// One row of a day list. A day's rows are flat: a group row, then (when expanded) its children and an
/// "Add item" row for the group. Keyed by kind and id, so a row keeps its view while the list changes.
/// </summary>
public sealed partial class QuickRowViewModel(ThisWeekViewModel owner, QuickRowKind kind, TaskItem item) : ObservableObject
{
    internal ThisWeekViewModel Owner { get; } = owner;
    public QuickRowKind Kind { get; } = kind;
    /// <summary>The task (for a GroupAdd row: its group).</summary>
    public TaskItem Item { get; private set; } = item;
    /// <summary>The group a child or GroupAdd row belongs to.</summary>
    internal TaskItem? Group { get; private set; }
    internal string RowKey => Key(Kind, Item.Id);
    internal static string Key(QuickRowKind kind, Guid id) => $"{kind}:{id}";

    public bool IsChild => Group is not null;
    public string Title => Item.Title;
    public string TimeText => Item.StartTime is { } t && Kind != QuickRowKind.GroupAdd ? QuickList.FormatTime(t) : "";
    public bool HasTime => Item.StartTime is not null;
    /// <summary>The day has timed rows, so every row keeps the time gutter.</summary>
    public bool ShowGutter { get; private set; }
    public bool IsChecked => Item.CompletedAt is not null;
    public bool IsExpanded => !Item.IsCollapsed;
    public bool IsOverdue { get; private set; }
    public bool IsComplete { get; private set; }
    /// <summary>Checked item or complete group: struck through and dimmed.</summary>
    public bool IsDone => Kind == QuickRowKind.Item ? IsChecked : IsComplete;
    /// <summary>Group: <c>2/3</c>.</summary>
    public string Progress { get; private set; } = "";
    public string CheckName => $"Done: {Title}";
    public string AddToGroupName => $"Add item to {Title}";

    [ObservableProperty]
    public partial bool IsEditing { get; set; }

    [ObservableProperty]
    public partial string EditText { get; set; } = "";

    /// <summary>The edit starts with the start time selected (Set start time).</summary>
    internal bool SelectTimeOnEdit { get; private set; }

    [ObservableProperty]
    public partial bool IsAdding { get; set; }

    [ObservableProperty]
    public partial string AddText { get; set; } = "";

    /// <summary>1 while the overdue badge highlights this row.</summary>
    [ObservableProperty]
    public partial double Highlight { get; set; }

    internal void Update(TaskItem item, TaskItem? group, bool showGutter, bool overdue, bool complete, string progress)
    {
        Item = item;
        Group = group;
        ShowGutter = showGutter;
        IsOverdue = overdue;
        IsComplete = complete;
        Progress = progress;
        foreach (var name in (string[])[nameof(Item), nameof(IsChild), nameof(Title), nameof(TimeText), nameof(HasTime), nameof(ShowGutter),
            nameof(IsChecked), nameof(IsExpanded), nameof(IsOverdue), nameof(IsComplete), nameof(IsDone), nameof(Progress), nameof(CheckName), nameof(AddToGroupName), nameof(CanMakeGroup)])
            OnPropertyChanged(name);
    }

    [RelayCommand]
    private void ToggleChecked() => Owner.SetChecked(this, !IsChecked);

    [RelayCommand]
    private void ToggleExpanded() => Owner.SetExpanded(this, !IsExpanded);

    [RelayCommand]
    internal void Edit()
    {
        SelectTimeOnEdit = false;
        EditText = QuickList.FormatEntry(Item);
        IsEditing = true;
    }

    /// <summary>Opens the inline edit with a start time in front, selected, to type over.</summary>
    [RelayCommand]
    private void SetStartTime()
    {
        var time = Item.StartTime ?? new TimeOnly(Math.Min(23, DateTime.Now.Hour + 1), 0);
        SelectTimeOnEdit = true;
        EditText = $"{QuickList.FormatTime(time)} {Item.Title}";
        IsEditing = true;
    }

    [RelayCommand]
    private void ClearStartTime() => Owner.SetStartTime(this, null);

    [RelayCommand]
    private void MakeGroup() => Owner.MakeGroup(this);

    [RelayCommand]
    private void Ungroup() => Owner.Ungroup(this);

    [RelayCommand]
    private void Delete() => Owner.Delete(this);

    [RelayCommand]
    private void StartAdding() => IsAdding = true;

    /// <summary>Saves the inline edit (Enter, focus lost). Blank text keeps the old title.</summary>
    internal void CommitEdit()
    {
        if (!IsEditing) return;
        IsEditing = false;
        Owner.SetText(this, EditText);
    }

    internal void CancelEdit()
    {
        EditText = QuickList.FormatEntry(Item);
        IsEditing = false;
    }

    /// <summary>The list item's name for Narrator and UI automation.</summary>
    public override string ToString() => Kind switch
    {
        QuickRowKind.GroupAdd => AddToGroupName,
        QuickRowKind.Group => $"Group {Title}, {(IsComplete ? "complete" : Progress)}",
        _ => $"{(HasTime ? TimeText + " " : "")}{Title}{(IsChecked ? ", done" : "")}{(IsOverdue ? ", overdue" : "")}",
    };

    public bool CanMakeGroup => Kind == QuickRowKind.Item && !IsChild;
    public bool IsGroup => Kind == QuickRowKind.Group;
}

/// <summary>A day of This week: its header (<see cref="DayViewModel"/>), its rows and its add field.</summary>
public sealed partial class QuickDayViewModel(ThisWeekViewModel owner, DateOnly date, DateOnly today) : DayViewModel(date, today)
{
    public ThisWeekViewModel Owner { get; } = owner;
    public ObservableCollection<QuickRowViewModel> Rows { get; } = [];
    public ObservableCollection<OverdueEntryViewModel> EarlierOverdue => Owner.EarlierOverdue;
    public bool IsPast { get; } = date < today;

    [ObservableProperty]
    public partial bool IsAdding { get; set; }

    [ObservableProperty]
    public partial string AddText { get; set; } = "";

    /// <summary>Today only: overdue rows on earlier days, this week and before.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OverdueText), nameof(HasOverdue))]
    public partial int OverdueCount { get; set; }

    public string OverdueText => $"{OverdueCount} overdue";
    public bool HasOverdue => OverdueCount > 0;

    [RelayCommand]
    private void StartAdding() => IsAdding = true;
}

/// <summary>An overdue row from an earlier week, in the overdue badge's flyout.</summary>
public sealed partial class OverdueEntryViewModel(ThisWeekViewModel owner, TaskItem item)
{
    public string Title { get; } = item.Kind == TaskKind.Group ? $"{item.Title} (group)" : item.Title;
    public string DateText { get; } = item.ScheduledDate!.Value.ToString("ddd d MMM", CultureInfo.InvariantCulture);

    [RelayCommand]
    private void MoveToToday() => owner.MoveToToday(item);

    [RelayCommand]
    private void Delete() => owner.Delete(item);
}

/// <summary>Where a dragged row lands: the gap (row index) for the drop line, and the container and index for the move.</summary>
public readonly record struct QuickDropTarget(int Gap, TaskItem? Group, int Index);

/// <summary>This week: the seven day lists of the current ISO week, and every change to quick items.</summary>
public sealed partial class ThisWeekViewModel : ObservableObject
{
    private readonly DataService _data;
    private readonly Dictionary<string, QuickRowViewModel> _rows = [];
    private DateOnly _today;

    internal ThisWeekViewModel(DataService data, DateOnly today)
    {
        _data = data;
        data.Changed += Refresh;
        SetToday(today);
    }

    public ObservableCollection<QuickDayViewModel> Days { get; } = [];

    public ObservableCollection<OverdueEntryViewModel> EarlierOverdue { get; } = [];

    [ObservableProperty]
    public partial string Range { get; set; } = "";

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    private static DateTimeOffset Now => DateTimeOffset.UtcNow;
    private DataPayload Data => _data.Data;

    internal void SetToday(DateOnly today)
    {
        _today = today;
        var monday = Week.MondayOf(today);
        Days.Clear();
        _rows.Clear();
        for (var i = 0; i < 7; i++) Days.Add(new QuickDayViewModel(this, monday.AddDays(i), today));
        Range = Week.FormatRange(monday);
        Refresh();
    }

    /// <summary>Rebuilds the rows from the data, reusing row view models (and so their views) by key.</summary>
    private void Refresh()
    {
        var data = Data;
        var seen = new HashSet<string>();
        foreach (var day in Days)
        {
            var top = QuickList.TopLevel(data, day.Date);
            var rows = new List<(QuickRowKind kind, TaskItem item, TaskItem? group)>();
            var timed = false;
            foreach (var t in top)
            {
                timed |= t.StartTime is not null;
                if (t.Kind != TaskKind.Group) { rows.Add((QuickRowKind.Item, t, null)); continue; }
                rows.Add((QuickRowKind.Group, t, null));
                if (t.IsCollapsed) continue;
                foreach (var c in QuickList.Children(data, t))
                {
                    timed |= c.StartTime is not null;
                    rows.Add((QuickRowKind.Item, c, t));
                }
                rows.Add((QuickRowKind.GroupAdd, t, t));
            }

            var wanted = new List<QuickRowViewModel>(rows.Count);
            foreach (var (kind, item, group) in rows)
            {
                var key = QuickRowViewModel.Key(kind, item.Id);
                seen.Add(key);
                if (!_rows.TryGetValue(key, out var row)) _rows[key] = row = new QuickRowViewModel(this, kind, item);
                var children = kind == QuickRowKind.Group ? data.Tasks.Where(c => c.ParentId == item.Id).ToList() : null;
                row.Update(item, group, timed,
                    kind != QuickRowKind.GroupAdd && QuickList.IsOverdue(data, item, _today),
                    kind == QuickRowKind.Group && DataRules.IsGroupComplete(data, item),
                    children is { Count: > 0 } ? $"{children.Count(c => c.CompletedAt is not null)}/{children.Count}" : "");
                wanted.Add(row);
            }
            Ui.Sync(day.Rows, wanted);
            if (day.IsToday) day.OverdueCount = QuickList.Overdue(data, _today, _today).Count;
        }
        foreach (var key in _rows.Keys.Where(k => !seen.Contains(k)).ToList()) _rows.Remove(key);

        EarlierOverdue.Clear();
        foreach (var t in QuickList.Overdue(data, Week.MondayOf(_today), _today)) EarlierOverdue.Add(new OverdueEntryViewModel(this, t));
        IsEmpty = Days.All(d => d.Rows.Count == 0);
    }

    private void Change(Action change)
    {
        change();
        _data.MarkChanged(); // raises Changed, which refreshes the rows
    }

    // ---------------------------------------------------------------- operations

    /// <summary>Enter in a day's add field: adds the item; the field stays open.</summary>
    internal void Add(QuickDayViewModel day)
    {
        var text = day.AddText;
        day.AddText = "";
        if (text.Trim().Length > 0) Change(() => QuickList.Add(Data, day.Date, null, text, Now));
    }

    /// <summary>Enter in a group's add row.</summary>
    internal void Add(QuickRowViewModel groupAdd)
    {
        var text = groupAdd.AddText;
        groupAdd.AddText = "";
        if (text.Trim().Length > 0) Change(() => QuickList.Add(Data, groupAdd.Item.ScheduledDate!.Value, groupAdd.Item, text, Now));
    }

    internal void SetText(QuickRowViewModel row, string text) => Change(() => QuickList.SetText(row.Item, text, Now));

    internal void SetChecked(QuickRowViewModel row, bool done) => Change(() => QuickList.SetChecked(row.Item, done, Now));

    internal void SetExpanded(QuickRowViewModel row, bool expanded) => Change(() => QuickList.SetCollapsed(row.Item, !expanded, Now));

    internal void SetStartTime(QuickRowViewModel row, TimeOnly? time) => Change(() => QuickList.SetStartTime(row.Item, time, Now));

    /// <summary>The item becomes an empty, expanded group, with its add row open for the first child.</summary>
    internal void MakeGroup(QuickRowViewModel row)
    {
        Change(() => DataRules.MakeGroup(row.Item, Now));
        if (_rows.TryGetValue(QuickRowViewModel.Key(QuickRowKind.GroupAdd, row.Item.Id), out var add)) add.IsAdding = true;
    }

    internal void Ungroup(QuickRowViewModel row) => Change(() => QuickList.Ungroup(Data, row.Item, Now));

    internal void Delete(QuickRowViewModel row) => Delete(row.Item);

    internal void Delete(TaskItem item)
    {
        Change(() => QuickList.Delete(Data, item));
        App.Window.ViewModel.ShowDeleted($"“{item.Title}”");
    }

    internal void MoveToToday(TaskItem item) => Change(() => QuickList.Move(Data, item, _today, null, int.MaxValue, Now));

    /// <summary>
    /// Maps a gap between rows of <paramref name="day"/> (0 = above the first row) to a drop target. A gap above a
    /// child or a group's add row is inside that group; any other gap is on the day's top level. Groups don't nest,
    /// so a group dropped inside a group lands after it.
    /// </summary>
    public QuickDropTarget ResolveDrop(QuickRowViewModel dragged, QuickDayViewModel day, int gap)
    {
        var rows = day.Rows;
        var group = gap < rows.Count ? rows[gap].Group : null;
        if (group is not null && dragged.Kind == QuickRowKind.Group)
        {
            gap = rows.Select((r, i) => (r, i)).Last(x => x.r.Group == group || x.r.Item == group).i + 1;
            group = null;
        }
        var before = rows.Take(gap).Where(r => r.Item != dragged.Item && r.Kind != QuickRowKind.GroupAdd);
        var index = group is null ? before.Count(r => !r.IsChild) : before.Count(r => r.Group == group);
        return new QuickDropTarget(gap, group, index);
    }

    public void Drop(QuickRowViewModel dragged, QuickDayViewModel day, QuickDropTarget target) =>
        Change(() => QuickList.Move(Data, dragged.Item, day.Date, target.Group, target.Index, Now));

    /// <summary>The overdue badge: briefly highlights the overdue rows on the past days of this week.</summary>
    public async void HighlightOverdue()
    {
        var rows = Days.Where(d => d.IsPast).SelectMany(d => d.Rows).Where(r => r.IsOverdue).ToList();
        foreach (var r in rows) r.Highlight = 1;
        await Task.Delay(1500); // resumes on the UI thread
        foreach (var r in rows) r.Highlight = 0;
    }
}
