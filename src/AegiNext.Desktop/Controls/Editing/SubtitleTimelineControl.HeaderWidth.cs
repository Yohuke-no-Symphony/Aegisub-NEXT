using AegiNext.Desktop.Settings;
using Avalonia;
using Avalonia.Input;

namespace AegiNext.Desktop.Controls;

public sealed partial class SubtitleTimelineControl
{
    private const double HEADER_GRIP_WIDTH = 4;
    private const double MINIMUM_TIMELINE_BODY_WIDTH = 128;
    private double headerResizeOffset;
    private double? headerResizeWidth;

    public static readonly StyledProperty<double> PreferredHeaderWidthProperty =
        AvaloniaProperty.Register<SubtitleTimelineControl, double>(nameof(PreferredHeaderWidth),
            WorkbenchPreferences.DEFAULT_TIMELINE_HEADER_WIDTH,
            validate: width => double.IsFinite(width) && width >= WorkbenchPreferences.MINIMUM_TIMELINE_HEADER_WIDTH);

    public double PreferredHeaderWidth
    {
        get => GetValue(PreferredHeaderWidthProperty);
        set => SetValue(PreferredHeaderWidthProperty, value);
    }

    internal double HeaderWidth => Math.Min(headerResizeWidth ?? PreferredHeaderWidth, MaximumHeaderWidth);
    private double MaximumHeaderWidth => Math.Max(Bounds.Width / 2, Bounds.Width - MINIMUM_TIMELINE_BODY_WIDTH);

    internal bool IsHeaderResizePoint(Point point) =>
        MaximumHeaderWidth > WorkbenchPreferences.MINIMUM_TIMELINE_HEADER_WIDTH &&
        point.X > HeaderWidth - HEADER_GRIP_WIDTH && point.X <= HeaderWidth && point.Y >= 0 && point.Y < Bounds.Height;

    private bool TryBeginHeaderResize(PointerPressedEventArgs e)
    {
        var point = e.GetPosition(this);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || !IsHeaderResizePoint(point))
        {
            return false;
        }

        CancelGesture();
        Focus();
        headerResizeOffset = HeaderWidth - point.X;
        headerResizeWidth = HeaderWidth;
        dragMode = TimelineDragMode.HEADER_RESIZE;
        capturedPointer = e.Pointer;
        e.Pointer.Capture(this);
        Cursor = resizeCursor;
        e.Handled = true;
        return true;
    }

    private void UpdateHeaderResize(double x)
    {
        var width = Math.Clamp(x + headerResizeOffset, WorkbenchPreferences.MINIMUM_TIMELINE_HEADER_WIDTH,
            Math.Max(WorkbenchPreferences.MINIMUM_TIMELINE_HEADER_WIDTH, MaximumHeaderWidth));
        if (headerResizeWidth == width)
        {
            return;
        }

        headerResizeWidth = width;
        if (VisualRoot is not null)
        {
            DeferViewportDrawingCache();
        }
        PublishViewport(viewport, false);
    }

    private void FinishHeaderResize(bool commit)
    {
        var width = HeaderWidth;
        headerResizeWidth = null;
        dragMode = TimelineDragMode.NONE;
        var pointer = capturedPointer;
        capturedPointer = null;
        pointer?.Capture(null);
        Cursor = null;
        if (commit && width >= WorkbenchPreferences.MINIMUM_TIMELINE_HEADER_WIDTH && width != HeaderWidth)
        {
            SetCurrentValue(PreferredHeaderWidthProperty, width);
        }
        else
        {
            PublishViewport(viewport, false);
        }
    }
}
