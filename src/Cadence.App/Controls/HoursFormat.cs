using System.Globalization;
using Windows.Globalization.NumberFormatting;

namespace Cadence.Controls;

/// <summary>Hours in a NumberBox: a comma and a point both work as the decimal sign, whatever the region; shown with a point, like all hours in the app.</summary>
public sealed partial class HoursFormat : INumberFormatter2, INumberParser
{
    public string FormatDouble(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    public string FormatInt(long value) => value.ToString(CultureInfo.InvariantCulture);
    public string FormatUInt(ulong value) => value.ToString(CultureInfo.InvariantCulture);

    public double? ParseDouble(string text) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;

    public long? ParseInt(string text) => (long?)ParseDouble(text);
    public ulong? ParseUInt(string text) => (ulong?)ParseDouble(text);
}
