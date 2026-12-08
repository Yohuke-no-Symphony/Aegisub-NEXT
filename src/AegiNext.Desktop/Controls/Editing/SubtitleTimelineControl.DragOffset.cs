using AegiNext.Core.Timing;
using AegiNext.Desktop.Editing;
using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;

namespace AegiNext.Desktop.Controls;

public sealed partial class SubtitleTimelineControl
{
    private bool showDragOffsetTooltip = true;
    private Point dragOffsetPointer;
    private MediaTime? dragOffset;
    private bool showDragTimestampTooltip = true;
    private bool showTimestampOnClick = true;
    private MediaTime? clickedTimestamp;
    private IDisposable? clickedTimestampTimer;
    private Point? dragTimestampPressPoint;
    private bool dragTimestampMoved;

    internal MediaTime? TimestampTooltipTime
    {
        get
        {
            if (!showDragTimestampTooltip)
            {
                return null;
            }
            if (!dragTimestampMoved)
            {
                return clickedTimestamp;
            }
            if (IsSeeking)
            {
                return lastSeekRequest;
            }
            if (!dragOffset.HasValue || !validDrop)
            {
                return null;
            }

            var time = dragMode is TimelineDragMode.TRIM_END or TimelineDragMode.EFFECT_TRIM_END ? pendingEnd : pendingStart;
            if (dragMode is TimelineDragMode.EFFECT_MOVE or TimelineDragMode.EFFECT_TRIM_START or TimelineDragMode.EFFECT_TRIM_END &&
                layersById.TryGetValue(dragId, out var layer))
            {
                return time + (layer.Start - layer.AnimationOffset);
            }

            return time;
        }
    }

    internal bool ShowDragOffsetTooltip
    {
        get => showDragOffsetTooltip;
        set
        {
            showDragOffsetTooltip = value;
            interactionOverlay.InvalidateVisual();
        }
    }

    internal bool ShowDragTimestampTooltip
    {
        get => showDragTimestampTooltip;
        set
        {
            showDragTimestampTooltip = value;
            if (!value)
            {
                ClearClickedTimestamp();
            }
            interactionOverlay.InvalidateVisual();
        }
    }

    internal bool ShowTimestampOnClick
    {
        get => showTimestampOnClick;
        set
        {
            showTimestampOnClick = value;
            if (!value)
            {
                ClearClickedTimestamp();
            }
        }
    }

    internal void ShowClickedTimestamp(MediaTime time)
    {
        if (!showDragTimestampTooltip || !showTimestampOnClick)
        {
            return;
        }

        clickedTimestampTimer?.Dispose();
        clickedTimestamp = time;
        clickedTimestampTimer = DispatcherTimer.RunOnce(ClearClickedTimestamp, TimeSpan.FromSeconds(1));
        interactionOverlay.InvalidateVisual();
    }

    private void ClearClickedTimestamp()
    {
        clickedTimestampTimer?.Dispose();
        clickedTimestampTimer = null;
        if (clickedTimestamp.HasValue)
        {
            clickedTimestamp = null;
            interactionOverlay.InvalidateVisual();
        }
    }

    private void BeginDragTimestamp(Point point)
    {
        dragTimestampPressPoint = point;
        dragTimestampMoved = false;
    }

    private void ObserveDragTimestampMovement(Point point)
    {
        const double dragThreshold = 3;
        if (dragTimestampPressPoint is not { } origin ||
            Math.Max(Math.Abs(point.X - origin.X), Math.Abs(point.Y - origin.Y)) < dragThreshold)
        {
            return;
        }

        dragTimestampPressPoint = null;
        dragTimestampMoved = true;
        interactionOverlay.InvalidateVisual();
    }

    private void ClearDragTimestamp()
    {
        dragTimestampPressPoint = null;
        dragTimestampMoved = false;
    }

    private void UpdateDragOffset(Point pointer)
    {
        var next = dragMode switch
        {
            TimelineDragMode.MOVE or TimelineDragMode.TRIM_START or TimelineDragMode.EFFECT_MOVE or
                TimelineDragMode.EFFECT_TRIM_START => pendingStart - originalStart,
            TimelineDragMode.TRIM_END or TimelineDragMode.EFFECT_TRIM_END => pendingEnd - originalEnd,
            _ => (MediaTime?)null
        };
        if (dragOffset != next || next.HasValue && dragOffsetPointer != pointer)
        {
            dragOffsetPointer = pointer;
            dragOffset = next;
            interactionOverlay.InvalidateVisual();
        }
    }

    private void ClearDragOffset() => dragOffset = null;

    private void DrawDragOffset(DrawingContext context)
    {
        if (!showDragOffsetTooltip || dragOffset is not { } offset || !validDrop)
        {
            return;
        }

        const double padding = 6;
        const double gap = 8;
        var layout = GetTextLayout(TimelineDragOffsetText.Format(offset), 11, drawingPalette.Foreground, 16);
        var width = layout.Width + padding * 2;
        var height = layout.Height + padding;
        var x = Math.Clamp(dragOffsetPointer.X - width / 2, 0, Math.Max(0, Bounds.Width - width));
        var abovePointer = dragOffsetPointer.Y - height - gap;
        var y = Math.Clamp(abovePointer >= RulerHeight ? abovePointer : dragOffsetPointer.Y + gap,
            0, Math.Max(0, Bounds.Height - height));
        context.DrawRectangle(drawingPalette.Track, drawingPalette.Grid, new(x, y, width, height), 4, 4);
        layout.Draw(context, new(x + padding, y + padding / 2));
    }

    private void DrawDragTimestamp(DrawingContext context)
    {
        if (TimestampTooltipTime is not { } time)
        {
            return;
        }

        const double horizontalPadding = 6;
        const double margin = 2;
        var foreground = drawingPalette.Playhead.Brush ?? drawingPalette.Foreground;
        var layout = GetTextLayout(TimelineTimeText.Format(time), 12, foreground, 16);
        var width = layout.Width + horizontalPadding * 2;
        var height = layout.Height + 4;
        var left = HeaderWidth + margin;
        var right = Bounds.Width - width - margin;
        if (right < left || height > Bounds.Height)
        {
            return;
        }

        var x = Math.Clamp(X(Seconds(time)) - width / 2, left, right);
        var y = Math.Max(0, (RulerHeight - height) / 2);
        context.DrawRectangle(drawingPalette.Track, drawingPalette.Grid, new(x, y, width, height), 4, 4);
        layout.Draw(context, new(x + horizontalPadding, y + 2));
    }
}
