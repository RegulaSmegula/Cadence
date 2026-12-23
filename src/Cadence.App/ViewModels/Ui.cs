using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Cadence.Core.Model;

namespace Cadence.ViewModels;

/// <summary>Small conversions between the model and XAML, shared by the view models and x:Bind.</summary>
public static class Ui
{
    /// <summary>Makes <paramref name="list"/> equal to <paramref name="wanted"/> with moves, inserts and removes (keeps views and animates).</summary>
    public static void Sync<T>(ObservableCollection<T> list, List<T> wanted) where T : class
    {
        var keep = wanted.ToHashSet();
        for (var i = list.Count - 1; i >= 0; i--)
            if (!keep.Contains(list[i])) list.RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < list.Count && list[i] == wanted[i]) continue;
            var at = list.IndexOf(wanted[i]);
            if (at >= 0) list.Move(at, i);
            else list.Insert(i, wanted[i]);
        }
    }

    /// <summary>
    /// Gives memory back after a burst of work (startup, a save, a closed overlay), in about 20 ms off the UI thread, of which
    /// the app stands still for a few at a time. The .NET heap is small and rarely causes a
    /// collection by itself, so the garbage, and the native memory it holds on to, would stay.
    /// </summary>
    internal static void FreeMemory() => Task.Run(() =>
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    });

    /// <summary>A stored <c>#RRGGBB</c> project or epic colour (grey if it can't be read).</summary>
    public static Windows.UI.Color Color(string? hex) => AppearanceSettingsViewModel.ParseHex(hex, Windows.UI.Color.FromArgb(255, 107, 122, 144));

    public static SolidColorBrush Brush(string? hex) => new(Color(hex));

    /// <summary>A CalendarDatePicker value for a stored day: noon local time, so no time zone shift can change the day.</summary>
    public static DateTimeOffset? ToPicker(DateOnly? day) => day is { } d ? new DateTimeOffset(d.ToDateTime(new TimeOnly(12, 0))) : null;

    public static DateOnly? FromPicker(DateTimeOffset? date) => date is { } d ? DateOnly.FromDateTime(d.LocalDateTime) : null;

    /// <summary>In <see cref="TaskItemStatus"/> order.</summary>
    public static readonly string[] StatusNames = ["Backlog", "To Do", "In Progress", "Review", "Done"];

    public static string PriorityGlyph(Priority priority) => priority switch
    {
        Priority.Urgent => "\uE7BA",
        Priority.High => "\uE74A",
        Priority.Medium => "\uE738",
        Priority.Low => "\uE74B",
        _ => "",
    };

    public static string? PriorityTip(Priority priority) => priority == Priority.None ? null : $"{priority} priority";

    /// <summary>A ring that fills up; Done is a check mark.</summary>
    public static string StatusGlyph(TaskItemStatus status) => status switch
    {
        TaskItemStatus.InProgress => "\uECCB",
        TaskItemStatus.Review => "\uE7B3",
        TaskItemStatus.Done => "\uE73E",
        _ => "\uEA3A",
    };

    public static Microsoft.UI.Xaml.Style StatusStyle(TaskItemStatus status) =>
        (Microsoft.UI.Xaml.Style)Application.Current.Resources[status switch
        {
            TaskItemStatus.InProgress or TaskItemStatus.Review => "AccentIconStyle",
            TaskItemStatus.Backlog => "TertiaryIconStyle",
            _ => "SecondaryIconStyle",
        }];

    public static string StatusTip(TaskItemStatus status) => status == TaskItemStatus.Done ? "Done" : $"{StatusNames[(int)status]} · tick when done";

    /// <summary>A Narrator name that says what a button in a list is about: "Remove step Buy paint".</summary>
    public static string Label(string action, string what) => $"{action} {what}";

    /// <summary><c>Created 21 Dec 2026, 9:05 · Updated …</c></summary>
    public static string Stamps(DateTimeOffset created, DateTimeOffset updated) => $"Created {Stamp(created)} · Updated {Stamp(updated)}";

    private static string Stamp(DateTimeOffset at) => at.ToLocalTime().ToString("d MMM yyyy, H:mm", System.Globalization.CultureInfo.InvariantCulture);

    public static double Opaque(bool value) => value ? 1 : 0;

    /// <summary>For CheckBox.IsChecked, which is nullable.</summary>
    public static bool? Box(bool value) => value;

    public static Visibility ShowIf(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility HideIf(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
    public static Visibility ShowIfText(string? value) => string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
}
