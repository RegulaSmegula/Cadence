using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Cadence.Controls;

/// <summary>
/// Equal-width columns side by side, all as tall as the tallest (the 7-day rows, later the board).
/// For a minimum column width, give the ItemsControl a MinWidth and wrap it in a horizontal ScrollViewer
/// (see DashboardView.FitToViewport).
/// </summary>
public sealed partial class ColumnsPanel : Panel
{
    public double Spacing { get; set; }

    private double ColumnWidth(double total) =>
        Children.Count == 0 ? 0 : Math.Max(0, (total - Spacing * (Children.Count - 1)) / Children.Count);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 160 : ColumnWidth(availableSize.Width);
        double height = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(width, availableSize.Height));
            height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Size(Children.Count * width + Spacing * Math.Max(0, Children.Count - 1), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = ColumnWidth(finalSize.Width);
        var x = 0.0;
        foreach (var child in Children)
        {
            child.Arrange(new Rect(x, 0, width, finalSize.Height));
            x += width + Spacing;
        }
        return finalSize;
    }
}
