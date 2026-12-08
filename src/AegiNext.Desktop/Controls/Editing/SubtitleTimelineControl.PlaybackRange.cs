using AegiNext.Core.Timing;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;

namespace AegiNext.Desktop.Controls;

public sealed partial class SubtitleTimelineControl
{
    private const double PLAYBACK_RANGE_DRAG_THRESHOLD = 4;
    private MediaTimeRange? playbackRange;
    private MediaTimeRange? playbackRangeDraft;
    private Point playbackRangePress;
    private MediaTime playbackRangePlayhead;
    private MediaTime playbackRangeAnchor;
    private bool playbackRangeMoved;

    internal event Action<MediaTimeRange>? PlaybackRangeSelected;
    internal event EventHandler? PlaybackRangeCleared;

    internal MediaTimeRange? PlaybackRange
    {
        get => playbackRange;
        set
        {
            if (playbackRange != value)
            {
                playbackRange = value;
                interactionOverlay.InvalidateVisual();
            }
        }
    }

    private bool TryBeginPlaybackRange(PointerPressedEventArgs e)
    {
        var point = e.GetPosition(this);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ||
            (e.KeyModifiers & KeyModifiers.Shift) == 0 || point.X < HeaderWidth || point.Y >= RulerHeight)
        {
            return false;
        }

        CancelDrag();
        Focus();
        playbackRangePress = point;
        playbackRangePlayhead = ClampPlaybackRangeTime(position);
        playbackRangeAnchor = PlaybackRangeTimeAt(point.X, e.KeyModifiers);
        playbackRangeMoved = false;
        dragMode = TimelineDragMode.PLAYBACK_RANGE;
        capturedPointer = e.Pointer;
        capturedPointer.Capture(this);
        e.Handled = true;
        return true;
    }

    private void UpdatePlaybackRange(Point pointer, KeyModifiers modifiers)
    {
        playbackRangeMoved |= Math.Abs(pointer.X - playbackRangePress.X) >= PLAYBACK_RANGE_DRAG_THRESHOLD;
        playbackRangeDraft = playbackRangeMoved
            ? CreatePlaybackRange(playbackRangeAnchor, PlaybackRangeTimeAt(pointer.X, modifiers))
            : null;
        interactionOverlay.InvalidateVisual();
    }

    private void CompletePlaybackRange(Point pointer, KeyModifiers modifiers)
    {
        UpdatePlaybackRange(pointer, modifiers);
        var range = playbackRangeMoved ? playbackRangeDraft
            : CreatePlaybackRange(playbackRangePlayhead, playbackRangeAnchor);
        CancelDrag();
        if (range is not null)
        {
            PlaybackRange = range;
            PlaybackRangeSelected?.Invoke(range);
        }
    }

    private MediaTime PlaybackRangeTimeAt(double x, KeyModifiers modifiers) =>
        ClampPlaybackRangeTime(TimeAt(Math.Clamp(x, HeaderWidth, Math.Max(HeaderWidth, Bounds.Width)), modifiers));

    private MediaTime ClampPlaybackRangeTime(MediaTime time) =>
        Max(MediaTime.Zero, Min(time, new((long)Math.Round(duration * 1_000_000), 1_000_000)));

    private static MediaTimeRange? CreatePlaybackRange(MediaTime first, MediaTime second) =>
        first == second ? null : new(Min(first, second), Max(first, second));

    private bool IsPlaybackRangeClearPoint(Point point) =>
        playbackRange is not null && point.X >= HeaderWidth &&
        FindKeyframe(point) is null && FindEffectClip(point) is null &&
        (RowAt(point.Y) is not { } row || !row.Clips.Any(clip => ClipRectangle(clip, row).Contains(point)));

    private void ClearPlaybackRange()
    {
        if (playbackRange is not null)
        {
            PlaybackRange = null;
            PlaybackRangeCleared?.Invoke(this, EventArgs.Empty);
        }
    }

    private void DrawPlaybackRange(DrawingContext context)
    {
        if ((playbackRangeDraft ?? playbackRange) is not { } range)
        {
            return;
        }

        var start = X(Seconds(range.Start));
        var end = X(Seconds(range.End));
        var left = Math.Max(HeaderWidth, start);
        var right = Math.Min(Bounds.Width, end);
        if (right <= left)
        {
            return;
        }

        using var clip = context.PushClip(new Rect(HeaderWidth, 0, Math.Max(0, Bounds.Width - HeaderWidth), Bounds.Height));
        context.DrawRectangle(drawingPalette.SnapFill, null, new(left, 0, right - left, Bounds.Height));
        if (start >= HeaderWidth)
        {
            context.DrawLine(drawingPalette.SnapBorder, new(start, 0), new(start, Bounds.Height));
        }
        if (end <= Bounds.Width)
        {
            context.DrawLine(drawingPalette.SnapBorder, new(end, 0), new(end, Bounds.Height));
        }
    }
}
