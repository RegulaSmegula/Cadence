using Cadence.Core.Dates;

namespace Cadence.Core.Tests;

public class WeekTests
{
    [Theory]
    [InlineData("2026-12-21", "2026-12-21")] // Monday
    [InlineData("2026-12-27", "2026-12-21")] // Sunday belongs to the week before it
    [InlineData("2027-01-01", "2026-12-28")] // across the year
    public void Monday_of(string day, string monday) =>
        Assert.Equal(DateOnly.Parse(monday), Week.MondayOf(DateOnly.Parse(day)));

    [Theory]
    [InlineData("2026-12-21", 52)]
    [InlineData("2026-12-28", 53)] // 2026 has 53 ISO weeks
    [InlineData("2027-01-03", 53)]
    [InlineData("2027-01-04", 1)]
    public void Iso_number(string day, int week) => Assert.Equal(week, Week.IsoNumber(DateOnly.Parse(day)));

    [Theory]
    [InlineData("2026-12-21", "21–27 Dec 2026")]
    [InlineData("2026-09-28", "28 Sep – 4 Oct 2026")]
    [InlineData("2026-12-28", "28 Dec 2026 – 3 Jan 2027")]
    public void Format_range(string monday, string text) => Assert.Equal(text, Week.FormatRange(DateOnly.Parse(monday)));
}
