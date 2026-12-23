using Cadence.Core.Model;

namespace Cadence.Core.Tests;

public class QuickListTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Mon = new(2026, 12, 21), Tue = Mon.AddDays(1), Wed = Mon.AddDays(2);

    [Theory]
    [InlineData("10:00 Working", 10, 0, "Working")]
    [InlineData("9:30 Gym", 9, 30, "Gym")]
    [InlineData("14.00 Call", 14, 0, "Call")]
    [InlineData("  7:05   Coffee  ", 7, 5, "Coffee")]
    public void Leading_time_becomes_the_start_time(string text, int h, int m, string title) =>
        Assert.Equal((new TimeOnly(h, m), title), QuickList.ParseEntry(text));

    [Theory]
    [InlineData("Buy milk")]
    [InlineData("10:00")]       // a time alone is a title
    [InlineData("25:00 Late")]  // not a time
    [InlineData("9:75 Odd")]
    [InlineData("3.5 hours of work")]
    public void Other_text_is_a_title(string text) =>
        Assert.Equal((null, text.Trim()), QuickList.ParseEntry(text));

    [Fact]
    public void Timed_rows_come_first_by_time_then_manual_order()
    {
        var data = new DataPayload();
        var a = QuickList.Add(data, Mon, null, "a", Now)!;
        var late = QuickList.Add(data, Mon, null, "14:00 late", Now)!;
        var b = QuickList.Add(data, Mon, null, "b", Now)!;
        var early = QuickList.Add(data, Mon, null, "9:00 early", Now)!;
        Assert.Equal([early, late, a, b], QuickList.TopLevel(data, Mon));
        Assert.Null(QuickList.Add(data, Mon, null, "   ", Now));
    }

    [Fact]
    public void Move_reorders_and_reschedules()
    {
        var data = new DataPayload();
        var a = QuickList.Add(data, Mon, null, "a", Now)!;
        var b = QuickList.Add(data, Mon, null, "b", Now)!;
        var c = QuickList.Add(data, Mon, null, "c", Now)!;

        QuickList.Move(data, c, Mon, null, 0, Now);
        Assert.Equal([c, a, b], QuickList.TopLevel(data, Mon));

        var x = QuickList.Add(data, Tue, null, "x", Now)!;
        QuickList.Move(data, a, Tue, null, 1, Now);
        Assert.Equal([c, b], QuickList.TopLevel(data, Mon));
        Assert.Equal([x, a], QuickList.TopLevel(data, Tue));
    }

    [Fact]
    public void Items_move_into_and_out_of_groups_and_groups_carry_their_children()
    {
        var data = new DataPayload();
        var group = QuickList.Add(data, Mon, null, "Playtest night", Now)!;
        DataRules.MakeGroup(group, Now);
        var child = QuickList.Add(data, Mon, group, "child", Now)!;
        var loose = QuickList.Add(data, Tue, null, "loose", Now)!;

        QuickList.Move(data, loose, Wed, group, 0, Now); // the group's day wins
        Assert.Equal([loose, child], QuickList.Children(data, group));
        Assert.Equal(Mon, loose.ScheduledDate);

        QuickList.Move(data, group, Wed, null, 0, Now);
        Assert.All(QuickList.Children(data, group), t => Assert.Equal(Wed, t.ScheduledDate));
        Assert.Equal([group], QuickList.TopLevel(data, Wed)); // children aren't top-level rows

        QuickList.Move(data, child, Wed, null, 5, Now);
        Assert.Null(child.ParentId);
        Assert.Equal([group, child], QuickList.TopLevel(data, Wed));

        Assert.Throws<InvalidOperationException>(() => QuickList.Move(data, group, Wed, group, 0, Now));
    }

    [Fact]
    public void Group_completion_follows_its_children()
    {
        var data = new DataPayload();
        var group = QuickList.Add(data, Mon, null, "g", Now)!;
        DataRules.MakeGroup(group, Now);
        Assert.False(DataRules.IsGroupComplete(data, group)); // empty
        var a = QuickList.Add(data, Mon, group, "a", Now)!;
        QuickList.SetChecked(a, true, Now);
        Assert.True(DataRules.IsGroupComplete(data, group));
        var b = QuickList.Add(data, Mon, group, "b", Now)!;
        Assert.False(DataRules.IsGroupComplete(data, group)); // added child
        QuickList.SetChecked(b, true, Now);
        QuickList.SetChecked(a, false, Now);
        Assert.False(DataRules.IsGroupComplete(data, group)); // unchecked child
    }

    [Fact]
    public void Ungroup_and_delete()
    {
        var data = new DataPayload();
        var before = QuickList.Add(data, Mon, null, "before", Now)!;
        var group = QuickList.Add(data, Mon, null, "g", Now)!;
        var after = QuickList.Add(data, Mon, null, "after", Now)!;
        DataRules.MakeGroup(group, Now);
        var a = QuickList.Add(data, Mon, group, "a", Now)!;
        var b = QuickList.Add(data, Mon, group, "b", Now)!;

        QuickList.Ungroup(data, group, Now);
        Assert.Equal([before, group, a, b, after], QuickList.TopLevel(data, Mon));
        Assert.Equal(TaskKind.Quick, group.Kind);
        Assert.Empty(DataRules.Validate(data));

        DataRules.MakeGroup(group, Now);
        QuickList.Move(data, a, Mon, group, 0, Now);
        QuickList.Delete(data, group);
        Assert.Equal([before, b, after], QuickList.TopLevel(data, Mon));
        Assert.DoesNotContain(a, data.Tasks);
    }

    [Fact]
    public void Overdue_is_unchecked_on_a_past_day()
    {
        var data = new DataPayload();
        var lastWeek = Mon.AddDays(-3);
        var old = QuickList.Add(data, lastWeek, null, "old", Now)!;
        var done = QuickList.Add(data, Mon, null, "done", Now)!;
        QuickList.SetChecked(done, true, Now);
        var open = QuickList.Add(data, Tue, null, "open", Now)!;
        var today = QuickList.Add(data, Wed, null, "today", Now)!;
        var group = QuickList.Add(data, Mon, null, "g", Now)!;
        DataRules.MakeGroup(group, Now);
        var child = QuickList.Add(data, Mon, group, "child", Now)!;

        Assert.False(QuickList.IsOverdue(data, today, Wed));
        Assert.False(QuickList.IsOverdue(data, done, Wed));
        Assert.True(QuickList.IsOverdue(data, child, Wed));
        Assert.Equal([old, group, open], QuickList.Overdue(data, Wed, Wed));
        Assert.Equal([old], QuickList.Overdue(data, Mon, Wed)); // earlier weeks only

        QuickList.SetChecked(child, true, Now);
        Assert.False(QuickList.IsOverdue(data, group, Wed));
    }
}
