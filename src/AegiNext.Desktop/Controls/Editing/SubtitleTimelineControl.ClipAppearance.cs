using AegiNext.Core.Timing;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Styling;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;

namespace AegiNext.Desktop.Controls;

public sealed partial class SubtitleTimelineControl
{
    private const double CLIP_BOUNDARY_WIDTH = 1.5;
    private (TimelineClipPalette Dark, TimelineClipPalette Light) clipPalettes = (new(), TimelineClipPalettes.Light);
    private TimelineClipPalette ClipPalette => ActualThemeVariant == ThemeVariant.Dark ? clipPalettes.Dark : clipPalettes.Light;
    private SolidColorBrush selectedClipBrush = new();
    private SolidColorBrush inactiveClipBrush = new();
    private SolidColorBrush selectedRangeBrush = new();
    private SolidColorBrush inactiveRangeBrush = new();
    private SolidColorBrush invalidRangeBrush = new();
    private Pen selectedStartPen = new(Brushes.Transparent, CLIP_BOUNDARY_WIDTH);
    private Pen selectedEndPen = new(Brushes.Transparent, CLIP_BOUNDARY_WIDTH);
    private Pen inactiveBoundaryPen = new(Brushes.Transparent, 1);
    private Pen selectedClipBorder = new(Brushes.Transparent, 1.5);
    private Pen inactiveClipBorder = new(Brushes.Transparent, 1);
    private readonly Dictionary<Guid, (SolidColorBrush Inactive, SolidColorBrush Selected, Pen Border)> colorTagAppearances = [];
    private Pen selectedColorTagBorder = new(Brushes.Transparent, 1.5);
    private IReadOnlyList<TimelineRow>? projectedRows;
    private Guid[] projectedSelection = [];
    private (TimelineDragMode Mode, Guid Id, MediaTime Start, MediaTime End, MediaTime Origin, bool Valid) projectedDrag;
    private Guid? projectedPreviewLayerId;
    private IReadOnlyList<TimelineClipRange> projectedFills = [];
    private IReadOnlyList<TimelineClipRange> visibleFills = [];
    private IReadOnlyList<(MediaTime Time, bool IsStart, bool IsSelected, bool IsInvalid)> visibleBoundaries = [];
    private long visibleRangeRevision = -1;
    private double visibleRangeStart;
    private double visibleRangeDuration;
    private TimelineTimingPreview? visibleRangePreview;
    internal long RangeProjectionBuildCount { get; private set; }
    private (MediaTime Time, bool IsStart, bool IsSelected, bool IsInvalid)[] projectedBoundaries = [];

    /// <summary>Apply dark and light clip colors. Refresh cached drawings only when the visible colors change.</summary>
    public void SetClipPalette(TimelineClipPalette value, TimelineClipPalette? light = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        light ??= TimelineClipPalettes.Resolve(value, true);
        if (clipPalettes == (value, light))
        {
            return;
        }

        value.Validate();
        light.Validate();
        var previous = ClipPalette;
        clipPalettes = (value, light);
        if (ClipPalette == previous)
        {
            return;
        }

        RefreshClipAppearance();
        InvalidateSceneDrawing();
        InvalidateVisual();
    }

    private void RefreshClipAppearance()
    {
        var palette = ClipPalette;
        selectedClipBrush = new(AudioGraphColorRamp.Parse(palette.SelectedClip));
        inactiveClipBrush = new(AudioGraphColorRamp.Parse(palette.InactiveClip));
        selectedRangeBrush = new(AudioGraphColorRamp.Parse(palette.SelectedRangeFill));
        inactiveRangeBrush = new(AudioGraphColorRamp.Parse(palette.InactiveRangeFill));
        mediaRangeBrush = new(AudioGraphColorRamp.Parse(palette.MediaRangeFill));
        selectedStartPen = new(new SolidColorBrush(AudioGraphColorRamp.Parse(palette.StartLine)), CLIP_BOUNDARY_WIDTH);
        selectedEndPen = new(new SolidColorBrush(AudioGraphColorRamp.Parse(palette.EndLine)), CLIP_BOUNDARY_WIDTH);
        inactiveBoundaryPen = new(inactiveClipBrush, 1);
        inactiveClipBorder = new(inactiveClipBrush, 1);
        selectedClipBorder = new(selectedClipBrush, 1.5);
        var invalid = drawingPalette.InvalidClip.Color;
        invalidRangeBrush = new(Color.FromArgb((byte)Math.Round(invalid.A * 0.15), invalid.R, invalid.G, invalid.B));
        RefreshColorTagAppearance();
    }

    private void RefreshColorTagAppearance()
    {
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        colorTagAppearances.Clear();
        foreach (var tag in document.ColorTags)
        {
            colorTagAppearances.Add(tag.Id, (
                SubtitleColorTagPalette.ResolveClipBackground(tag.ColorHex, dark, false),
                SubtitleColorTagPalette.ResolveClipBackground(tag.ColorHex, dark, true),
                new Pen(SubtitleColorTagPalette.ResolveSwatch(tag.ColorHex), 1)));
        }
        selectedColorTagBorder = new(drawingPalette.ActiveClipBorder, 1.5);
    }

    private void RefreshClipRangeProjection()
    {
        var state = (dragMode, dragId, pendingStart, pendingEnd, originalStart, validDrop);
        if (ReferenceEquals(projectedRows, rows) && projectedDrag == state && selectedIds.SetEquals(projectedSelection) && projectedPreviewLayerId == PreviewLayerId)
        {
            return;
        }

        var ranges = rows.SelectMany(ClipsForRow).DistinctBy(clip => clip.Id).Where(clip => clip.Id != PreviewLayerId).Select(clip =>
        {
            var layer = DisplayedLayer(clip);
            return new TimelineClipRange(layer.Start, layer.End, selectedIds.Contains(clip.Id), IsInvalidClipDrag(clip.Id));
        }).ToArray();
        projectedFills = TimelineClipRangeProjection.Partition(ranges);
        projectedBoundaries = ranges.SelectMany(range => new[]
            {
                (Time: range.Start, IsStart: true, range.IsSelected, range.IsInvalid),
                (Time: range.End, IsStart: false, range.IsSelected, range.IsInvalid)
            }).GroupBy(boundary => boundary.Time).Select(group => group.OrderByDescending(boundary => boundary.IsInvalid)
                .ThenByDescending(boundary => boundary.IsSelected).ThenBy(boundary => boundary.IsStart).First())
            .OrderBy(boundary => boundary.Time).ToArray();
        RangeProjectionBuildCount++;
        projectedPreviewLayerId = PreviewLayerId;
        projectedRows = rows;
        projectedDrag = state;
        projectedSelection = selectedIds.ToArray();
    }

    private void RefreshVisibleClipRanges()
    {
        if (visibleRangeRevision == RangeProjectionBuildCount && visibleRangeStart.Equals(ViewStart) &&
            visibleRangeDuration.Equals(VisibleDuration) && visibleRangePreview == timingPreview)
        {
            return;
        }
        var end = ViewStart + VisibleDuration;
        var first = LowerBound(projectedFills.Count, index => Seconds(projectedFills[index].End) > ViewStart);
        var fills = new List<TimelineClipRange>();
        for (var index = first; index < projectedFills.Count && Seconds(projectedFills[index].Start) < end; index++)
        {
            fills.Add(projectedFills[index]);
        }
        var boundaryFirst = LowerBound(projectedBoundaries.Length, index => Seconds(projectedBoundaries[index].Time) >= ViewStart);
        var boundaries = new List<(MediaTime Time, bool IsStart, bool IsSelected, bool IsInvalid)>();
        for (var index = boundaryFirst; index < projectedBoundaries.Length && Seconds(projectedBoundaries[index].Time) <= end; index++)
        {
            boundaries.Add(projectedBoundaries[index]);
        }
        if (PreviewLayerId is { } id && timingPreview is { } preview)
        {
            var selected = selectedIds.Contains(id);
            var invalid = IsInvalidClipDrag(id);
            fills.Add(new(preview.Start, preview.End, selected, invalid));
            visibleFills = TimelineClipRangeProjection.Partition(fills);
            boundaries.Add((preview.Start, true, selected, invalid));
            boundaries.Add((preview.End, false, selected, invalid));
            visibleBoundaries = boundaries.GroupBy(boundary => boundary.Time).Select(group => group
                    .OrderByDescending(boundary => boundary.IsInvalid).ThenByDescending(boundary => boundary.IsSelected)
                    .ThenBy(boundary => boundary.IsStart).First()).OrderBy(boundary => boundary.Time).ToArray();
        }
        else
        {
            visibleFills = fills;
            visibleBoundaries = boundaries;
        }
        visibleRangeRevision = RangeProjectionBuildCount;
        visibleRangeStart = ViewStart;
        visibleRangeDuration = VisibleDuration;
        visibleRangePreview = timingPreview;
    }

    private static int LowerBound(int count, Func<int, bool> matches)
    {
        var first = 0;
        while (first < count)
        {
            var middle = first + (count - first) / 2;
            if (matches(middle))
            {
                count = middle;
            }
            else
            {
                first = middle + 1;
            }
        }
        return first;
    }

    private bool IsInvalidClipDrag(Guid id) => HasActiveDrag && !validDrop && (dragId == id || movingClips.ContainsKey(id));

    private void DrawClipRangeFills(DrawingContext context, Rect body)
    {
        foreach (var range in visibleFills)
        {
            var left = Math.Max(body.Left, X(Seconds(range.Start)));
            var right = Math.Min(body.Right, X(Seconds(range.End)));
            if (left >= body.Right)
            {
                break;
            }
            if (left >= right)
            {
                continue;
            }

            var brush = range.IsInvalid ? invalidRangeBrush : range.IsSelected ? selectedRangeBrush : inactiveRangeBrush;
            context.DrawRectangle(brush, null, new(left, body.Top, right - left, body.Height));
        }
    }

    private void DrawClipBoundaries(DrawingContext context)
    {
        var body = BodyRectangle();
        using var clip = context.PushClip(body);
        foreach (var boundary in visibleBoundaries)
        {
            var x = X(Seconds(boundary.Time));
            if (x > body.Right)
            {
                break;
            }
            if (x < body.Left)
            {
                continue;
            }
            var pen = boundary.IsInvalid ? new Pen(drawingPalette.InvalidClip, CLIP_BOUNDARY_WIDTH)
                : !boundary.IsSelected ? inactiveBoundaryPen : boundary.IsStart ? selectedStartPen : selectedEndPen;
            DrawClipBoundary(context, body, x, pen);
        }
    }

    private static void DrawClipBoundary(DrawingContext context, Rect body, double x, Pen pen)
    {
        if (x >= body.Left && x <= body.Right)
        {
            context.DrawLine(pen, new(x, body.Top), new(x, body.Bottom));
        }
    }
}
