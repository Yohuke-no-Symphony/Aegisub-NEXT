namespace AegiNext.Desktop.Editing;

/// <summary>The timeline has unique time scaling, translation, and track scrolling capabilities; it does not hold any rendering resources.</summary>
public sealed record TimelineViewport(double StartSeconds = 0, double PixelsPerSecond = 48,
    double VerticalOffset = 0, double Width = 0, double Height = 0)
{
    internal const double MAX_PIXELS_PER_SECOND = 20000;
    public double VisibleDuration => Width / PixelsPerSecond;

    /// <summary>Limit the viewport to a limited project scope and a scrollable track range.</summary>
    public TimelineViewport Normalize(double duration, double contentHeight)
    {
        var width = Finite(Width, 0, double.MaxValue, 0);
        var height = Finite(Height, 0, double.MaxValue, 0);
        var extent = Finite(duration, 0.001, double.MaxValue, 1);
        var scale = Finite(PixelsPerSecond, Math.Min(0.01, width / extent), MAX_PIXELS_PER_SECOND, 48);
        scale = Math.Max(0.000001, scale);
        return this with
        {
            Width = width,
            Height = height,
            PixelsPerSecond = scale,
            StartSeconds = Finite(StartSeconds, 0, Math.Max(0, extent - width / scale), 0),
            VerticalOffset = Finite(VerticalOffset, 0, Math.Max(0, contentHeight - height), 0)
        };
    }

    /// <summary>Synchronize the size while maintaining the starting point and scaling. This allows for expanding the viewport to display the blanks at the end of the project.</summary>
    public TimelineViewport Resize(double width, double height, double duration, double contentHeight)
    {
        var resized = (this with { Width = width, Height = height }).Normalize(duration, contentHeight);
        return resized with { StartSeconds = Finite(StartSeconds, 0, double.MaxValue, 0) };
    }

    /// <summary>When scaling, maintain the project time under the pointer. At the boundaries, constrain according to the project scope.</summary>
    public TimelineViewport ZoomAt(double factor, double pointerX, double duration, double contentHeight)
    {
        if (!double.IsFinite(factor) || factor <= 0)
        {
            return this;
        }

        var x = Math.Clamp(pointerX, 0, Width);
        var time = StartSeconds + x / PixelsPerSecond;
        var scaled = (this with { PixelsPerSecond = PixelsPerSecond * factor }).Normalize(duration, contentHeight);
        return (scaled with { StartSeconds = time - x / scaled.PixelsPerSecond }).Normalize(duration, contentHeight);
    }

    /// <summary>To present the time of pixel translation and the position of the track.</summary>
    public TimelineViewport Pan(double horizontalPixels, double verticalPixels, double duration, double contentHeight)
    {
        return (this with
        {
            StartSeconds = StartSeconds + horizontalPixels / PixelsPerSecond,
            VerticalOffset = VerticalOffset + verticalPixels
        }).Normalize(duration, contentHeight);
    }

    private static double Finite(double value, double minimum, double maximum, double fallback)
    {
        return double.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : fallback;
    }
}
