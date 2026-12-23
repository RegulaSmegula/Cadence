using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Cadence.Controls;

/// <summary>Left to right, then onto the next line (WinUI has no panel for this). For tags and deadlines.</summary>
public sealed partial class WrapPanel : Panel
{
    private const double Gap = 6;

    protected override Size MeasureOverride(Size available)
    {
        foreach (var child in Children) child.Measure(available);
        return Lay(available.Width, null);
    }

    protected override Size ArrangeOverride(Size final)
    {
        Lay(final.Width, (child, at) => child.Arrange(at));
        return final;
    }

    private Size Lay(double width, Action<UIElement, Rect>? place)
    {
        double x = 0, y = 0, line = 0, widest = 0;
        foreach (var child in Children)
        {
            var size = child.DesiredSize;
            // Half a pixel of slack: layout rounding can arrange a hair narrower than was measured.
            if (x > 0 && x + size.Width > width + 0.5)
            {
                x = 0;
                y += line + Gap;
                line = 0;
            }
            place?.Invoke(child, new Rect(x, y, size.Width, size.Height));
            widest = Math.Max(widest, x + size.Width);
            line = Math.Max(line, size.Height);
            x += size.Width + Gap;
        }
        return new Size(widest, y + line);
    }
}
