using Avalonia;
using Avalonia.Controls;

namespace AegiNext.Desktop.Controls.Common;

/// <summary>The layout is based on the limited viewport of the host and the larger value required by each row. This ensures that the list does not become infinitely long or reach zero in height.</summary>
public class OverflowGrid : Grid
{
    private double viewportHeight = double.PositiveInfinity;

    internal void SetViewportHeight(double value)
    {
        if (!viewportHeight.Equals(value))
        {
            viewportHeight = value;
            InvalidateMeasure();
        }
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        if (!double.IsFinite(viewportHeight))
        {
            return base.MeasureOverride(availableSize);
        }

        var height = Math.Max(0, viewportHeight - Margin.Top - Margin.Bottom);
        var desired = base.MeasureOverride(new(availableSize.Width, height));
        var extentHeight = Math.Max(height, desired.Height);
        if (extentHeight > height)
        {
            desired = base.MeasureOverride(new(availableSize.Width, extentHeight));
        }

        return new(desired.Width, Math.Max(extentHeight, desired.Height));
    }
}
