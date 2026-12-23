using System.Globalization;

namespace Cadence.Core.Dates;

/// <summary>ISO 8601 weeks: Monday first, week 1 holds the year's first Thursday.</summary>
public static class Week
{
    public static DateOnly MondayOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    public static int IsoNumber(DateOnly day) => ISOWeek.GetWeekOfYear(day.ToDateTime(TimeOnly.MinValue));

    /// <summary>The week starting on <paramref name="monday"/>: <c>21–27 Dec 2026</c>, <c>28 Sep – 4 Oct 2026</c>, <c>28 Dec 2026 – 3 Jan 2027</c>.</summary>
    public static string FormatRange(DateOnly monday)
    {
        var sunday = monday.AddDays(6);
        var c = CultureInfo.InvariantCulture;
        if (monday.Year != sunday.Year) return $"{monday.ToString("d MMM yyyy", c)} – {sunday.ToString("d MMM yyyy", c)}";
        if (monday.Month != sunday.Month) return $"{monday.ToString("d MMM", c)} – {sunday.ToString("d MMM yyyy", c)}";
        return $"{monday.Day}–{sunday.ToString("d MMM yyyy", c)}";
    }
}
