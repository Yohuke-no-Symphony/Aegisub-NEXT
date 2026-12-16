using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Styling;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Styling;
using Avalonia.Threading;

namespace AegiNext.Desktop.Controls;

public sealed partial class SubtitleTimelineControl
{
    private const int VIEWPORT_CACHE_IDLE_MILLISECONDS = 100;
    private const int MAX_TEXT_LAYOUTS = 256;
    private readonly TimelineDrawingOverlay playheadOverlay;
    private readonly TimelineDrawingOverlay interactionOverlay;
    private readonly Dictionary<(string Text, double Size, IBrush Brush, double Height, double Width), TextLayout> textLayouts = [];
    private readonly Queue<(string Text, double Size, IBrush Brush, double Height, double Width)> textLayoutOrder = new();
    private readonly DispatcherTimer viewportCacheTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(VIEWPORT_CACHE_IDLE_MILLISECONDS)
    };
    private readonly TimelineDrawingCache audioDrawing = new();
    private readonly TimelineDrawingCache clipDrawing = new();
    private readonly TimelineDrawingCache trackHeaderDrawing = new();
    private readonly TimelineDrawingCache markerDrawing = new();
    private readonly TimelineDrawingCache previewDrawing = new();
    private (TimelineGridPalette Dark, TimelineGridPalette Light) gridPalettes = (new(), new());
    private TimelineGridPalette GridPalette => ActualThemeVariant == ThemeVariant.Dark ? gridPalettes.Dark : gridPalettes.Light;
    private (Pen TimeGrid, Pen TrackSeparator) gridPens;
    private Dictionary<Guid, TimelineVisibleClipIndex> rowClipIndexes = [];
    private Dictionary<Guid, ProjectLayer> subtitleLayersByCue = [];
    private readonly Dictionary<Guid, IReadOnlyList<ProjectLayer>> visibleClipsByRow = [];
    private IReadOnlyList<TimelineRow>? drawingRowsSnapshot;
    private TimelineViewport drawingViewport = new();
    private Guid? drawingPreviewLayerId;
    private Guid[] drawingSelection = [];
    private double drawingOrigin;
    private (IReadOnlyList<TimelineRow> Rows, double Offset, double Width, Guid? Selection, Guid? Solo)? trackHeaderState;
    private (TimelineDragMode Mode, Guid Id, MediaTime Start, MediaTime End, MediaTime Key, Guid? Track,
        Guid? Operation, bool OperationStart, bool Valid, bool Stretching) drawingDrag;

    internal long VisibleClipIndexBuildCount { get; private set; }
    internal long StaticDrawingBuildCount { get; private set; }
    internal long TextLayoutBuildCount { get; private set; }
    internal long CurveSampleCount { get; private set; }
    internal long TrackHeaderDrawingBuildCount { get; private set; }
    internal long TrackHeaderDrawingBytes => trackHeaderDrawing.AllocatedBytes;
    internal int VisibleClipProjectionCount { get; private set; }
    internal long VisibleClipQueryWorkCount { get; private set; }
    internal bool IsViewportDrawingDeferred => viewportCacheTimer.IsEnabled;
    internal long CachedDrawingBytes => audioDrawing.AllocatedBytes + clipDrawing.AllocatedBytes + TrackHeaderDrawingBytes +
        markerDrawing.AllocatedBytes + previewDrawing.AllocatedBytes;

    private Guid? PreviewLayerId => timingPreview is { } preview
        ? subtitleLayersByCue.GetValueOrDefault(preview.CueId)?.Id : null;

    internal void SetGridPalette(TimelineGridPalette dark, TimelineGridPalette light)
    {
        if (gridPalettes == (dark, light))
        {
            return;
        }
        dark.Validate();
        light.Validate();
        var previous = GridPalette;
        gridPalettes = (dark, light);
        if (previous == GridPalette)
        {
            return;
        }

        gridPens = CreateGridPens(GridPalette);
        if (previous.TrackSeparator != GridPalette.TrackSeparator)
        {
            audioDrawing.Dispose();
            clipDrawing.Dispose();
            trackHeaderDrawing.Dispose();
        }
        InvalidateVisual();
    }

    private static (Pen TimeGrid, Pen TrackSeparator) CreateGridPens(TimelineGridPalette palette)
    {
        return (new(new SolidColorBrush(AudioGraphColorRamp.Parse(palette.TimeGridLine))),
            new(new SolidColorBrush(AudioGraphColorRamp.Parse(palette.TrackSeparator))));
    }

    private void RenderCachedTimeline(DrawingContext context)
    {
        var host = TopLevel.GetTopLevel(this);
        var origin = host is null ? 0 : this.TranslatePoint(new(0, 0), host)?.X ?? 0;
        if (!drawingOrigin.Equals(origin))
        {
            drawingOrigin = origin;
            audioDrawing.Dispose();
        }
        RefreshDrawingState();
        RefreshClipRangeProjection();
        RefreshVisibleClipRanges();
        var scaling = host?.RenderScaling ?? 1;
        var cacheEnabled = !IsViewportDrawingDeferred && TimelineDrawingCache.CanCache(Bounds.Size, scaling, 5);
        var body = BodyRectangle();
        audioDrawing.Draw(context, Bounds.Size, scaling, cacheEnabled, drawing =>
        {
            drawing.DrawRectangle(drawingPalette.Surface, null, new(Bounds.Size));
            using var clip = drawing.PushClip(body);
            if (ShowAudioOnSeparateTracks)
            {
                DrawMediaRangeFill(drawing, body);
                DrawAudioTracks(drawing, body);
            }
            else
            {
                if (IsSpectrumVisible)
                {
                    DrawSpectrograms(drawing, body);
                }
                DrawMediaRangeFill(drawing, body);
                if (IsWaveformVisible)
                {
                    DrawWaveform(drawing, body);
                }
            }
        });
        using (context.PushClip(body))
        {
            DrawClipRangeFills(context, body);
        }
        clipDrawing.Draw(context, Bounds.Size, scaling, cacheEnabled, drawing =>
        {
            StaticDrawingBuildCount++;
            DrawTimelineRows(drawing, false);
        });
        if (PreviewLayerId.HasValue)
        {
            previewDrawing.Draw(context, Bounds.Size, scaling, cacheEnabled, drawing => DrawTimelineRows(drawing, true));
        }
        var headerState = (Rows: (IReadOnlyList<TimelineRow>)rows, viewport.VerticalOffset, HeaderWidth, selectedTrack, SoloTrackId);
        var scrollingVertically = trackHeaderState is { } previous && !previous.Offset.Equals(viewport.VerticalOffset);
        if (trackHeaderState != headerState)
        {
            trackHeaderDrawing.Dispose();
            trackHeaderState = headerState;
        }
        var headerSize = new Size(Math.Min(Bounds.Width, Math.Ceiling(HeaderWidth * scaling) / scaling), Bounds.Height);
        var cacheHeader = (!scrollingVertically || !IsViewportDrawingDeferred) && TimelineDrawingCache.CanCache(headerSize, scaling, 1);
        trackHeaderDrawing.Draw(context, headerSize, scaling, cacheHeader, DrawTrackHeaders);
        DrawSpeakerRows(context);
        DrawTimelineRuler(context);
        DrawClipBoundaries(context);
        DrawSnapIndicator(context);
        markerDrawing.Draw(context, Bounds.Size, scaling, cacheEnabled, drawing => DrawKeyframeMarkers(drawing, false));
        DrawKeyframeMarkers(context, true);
    }

    private void DrawPlayhead(DrawingContext context)
    {
        var playhead = X(Seconds(position));
        if (playhead >= HeaderWidth && playhead <= Bounds.Width + drawingPalette.Playhead.Thickness / 2)
        {
            context.DrawLine(drawingPalette.Playhead, new(playhead, 0), new(playhead, Bounds.Height));
        }
    }

    private void DrawInteractionOverlay(DrawingContext context)
    {
        DrawPlaybackRange(context);
        if (ContentHeight > viewport.Height && viewport.Height > 0)
        {
            var thumbHeight = Math.Max(12, viewport.Height * viewport.Height / ContentHeight);
            var thumbY = RulerHeight + viewport.VerticalOffset / (ContentHeight - viewport.Height) * (viewport.Height - thumbHeight);
            context.DrawRectangle(new SolidColorBrush(Color.Parse("#998B9AB1")), null,
                new(Bounds.Width - 5, thumbY, 4, thumbHeight), 2, 2);
        }
        DrawHoveredLabel(context, drawingPalette.Foreground, ActualThemeVariant == ThemeVariant.Dark);
        DrawTrackInsertion(context);
        DrawEffectInsertion(context);
        DrawDragOffset(context);
        DrawDragTimestamp(context);
    }

    private void RefreshDrawingState()
    {
        var drag = (dragMode == TimelineDragMode.SEEK ? TimelineDragMode.NONE : dragMode, dragId, pendingStart,
            pendingEnd, pendingKey, pendingTrackId, dragOperationId, dragOperationStart, validDrop, stretching);
        if (ReferenceEquals(drawingRowsSnapshot, rows) && drawingViewport == viewport && drawingDrag == drag &&
            drawingPreviewLayerId == PreviewLayerId && selectedIds.SetEquals(drawingSelection))
        {
            return;
        }
        InvalidateSceneDrawing();
        drawingRowsSnapshot = rows;
        drawingViewport = viewport;
        drawingDrag = drag;
        drawingPreviewLayerId = PreviewLayerId;
        drawingSelection = selectedIds.ToArray();
    }

    private void DeferViewportDrawingCache()
    {
        viewportCacheTimer.Stop();
        viewportCacheTimer.Start();
    }

    private void OnViewportDrawingSettled(object? sender, EventArgs e)
    {
        viewportCacheTimer.Stop();
        InvalidateVisual();
    }

    private void InvalidateSceneDrawing()
    {
        audioDrawing.Dispose();
        clipDrawing.Dispose();
        markerDrawing.Dispose();
        previewDrawing.Dispose();
        visibleClipsByRow.Clear();
        VisibleClipProjectionCount = 0;
        markersDirty = true;
        previewMarkersSnapshot = null;
    }

    private void DisposeDrawingCaches()
    {
        InvalidateSceneDrawing();
        trackHeaderDrawing.Dispose();
        trackHeaderState = null;
    }

    private TextLayout GetTextLayout(string text, double size, IBrush foreground,
        double lineHeight = double.NaN, double maximumWidth = double.PositiveInfinity)
    {
        var key = (text, size, foreground, lineHeight, maximumWidth);
        if (textLayouts.TryGetValue(key, out var layout))
        {
            return layout;
        }
        if (textLayouts.Count == MAX_TEXT_LAYOUTS)
        {
            textLayouts.Remove(textLayoutOrder.Dequeue(), out var expired);
            expired!.Dispose();
        }
        layout = WorkbenchTextFormatting.CreateLayout(this, text, size, foreground, lineHeight, maximumWidth);
        TextLayoutBuildCount++;
        textLayouts.Add(key, layout);
        textLayoutOrder.Enqueue(key);
        return layout;
    }

    private void ReleaseTextLayouts()
    {
        foreach (var layout in textLayouts.Values)
        {
            layout.Dispose();
        }
        textLayouts.Clear();
        textLayoutOrder.Clear();
    }

    private IReadOnlyList<ProjectLayer> VisibleClipsForRow(TimelineRow row)
    {
        if (visibleClipsByRow.TryGetValue(row.TrackId, out var result))
        {
            return result;
        }
        var padding = 9 / PixelsPerSecond;
        var start = new MediaTime((long)Math.Floor((ViewStart - padding) * 1000000), 1000000);
        var end = new MediaTime((long)Math.Ceiling((ViewStart + VisibleDuration + padding) * 1000000), 1000000);
        if (dragMode is not (TimelineDragMode.NONE or TimelineDragMode.SEEK or TimelineDragMode.HEADER_RESIZE or TimelineDragMode.TRACK_REORDER or TimelineDragMode.EFFECT_REORDER))
        {
            result = ClipsForRow(row).Where(clip =>
            {
                VisibleClipQueryWorkCount++;
                var displayed = DisplayedLayer(clip);
                return displayed.Start < end && displayed.End > start;
            }).ToArray();
        }
        else
        {
            if (rowClipIndexes.TryGetValue(row.TrackId, out var index))
            {
                result = index.Query(start, end);
                VisibleClipQueryWorkCount += index.LastVisitedNodeCount;
            }
            else
            {
                result = [];
            }
        }
        VisibleClipProjectionCount += result.Count;
        visibleClipsByRow.Add(row.TrackId, result);
        return result;
    }

    private IReadOnlyList<ProjectLayer> RenderingClipsForRow(TimelineRow row, bool previewOnly) => previewOnly
        ? PreviewLayerId is { } id && rowsByLayer.GetValueOrDefault(id)?.TrackId == row.TrackId ? [layersById[id]] : []
        : VisibleClipsForRow(row);

    private void DrawTimelineRows(DrawingContext context, bool previewOnly)
    {
        IReadOnlyList<TimelineRow> drawingRows = previewOnly
            ? PreviewLayerId is { } id && rowsByLayer.TryGetValue(id, out var previewRow) ? new[] { previewRow } : []
            : rows;
        using (context.PushClip(BodyRectangle()))
        {
            foreach (var row in drawingRows)
            {
                var y = RowY(row);
                if (y + row.Height < RulerHeight || y > Bounds.Height)
                {
                    continue;
                }

                if (!previewOnly)
                {
                    context.DrawLine(gridPens.TrackSeparator, new(HeaderWidth, y + row.Height), new(Bounds.Width, y + row.Height));
                }
                if (row.CurveHeight > 0)
                {
                    foreach (var clip in RenderingClipsForRow(row, previewOnly))
                    {
                        if ((clip.Id == PreviewLayerId) != previewOnly)
                        {
                            continue;
                        }
                        var layer = DisplayedLayer(clip);
                        var tracks = TracksFor(layer);
                        foreach (var block in row.Effects.ForLayer(clip.Id))
                        {
                            DrawEffectClip(context, clip, layer, block, tracks);
                        }
                    }
                }

                foreach (var clip in RenderingClipsForRow(row, previewOnly))
                {
                    if ((clip.Id == PreviewLayerId) != previewOnly)
                    {
                        continue;
                    }
                    var rectangle = ClipRectangle(clip, row);
                    if (rectangle.Right < HeaderWidth || rectangle.Left > Bounds.Width)
                    {
                        continue;
                    }

                    var active = selectedIds.Contains(clip.Id);
                    var invalid = IsInvalidClipDrag(clip.Id);
                    var appearance = (Inactive: inactiveClipBrush, Selected: selectedClipBrush, Border: inactiveClipBorder);
                    var hasColorTag = clip.SubtitleId is { } subtitleId && cuesById[subtitleId].ColorTagId is { } tagId &&
                        colorTagAppearances.TryGetValue(tagId, out appearance);
                    var background = invalid ? drawingPalette.InvalidClip
                        : hasColorTag ? active ? appearance.Selected : appearance.Inactive
                        : active ? selectedClipBrush : inactiveClipBrush;
                    var border = hasColorTag ? active ? selectedColorTagBorder : appearance.Border
                        : active ? selectedClipBorder : inactiveClipBorder;
                    context.DrawRectangle(background, border, rectangle, 3, 3);
                    using var clipOpacity = context.PushOpacity(active || invalid ? 1 : 0.6);
                    var maskBadge = ClipMaskBadgeRectangle(clip, rectangle);
                    if (maskBadge is { } badge)
                    {
                        if (badge.Width < badge.Height)
                        {
                            context.DrawRectangle(drawingPalette.ClipForeground, null, badge, 1, 1);
                        }
                        else
                        {
                            using (context.PushTransform(Matrix.CreateScale(badge.Width / 24, badge.Height / 24) *
                                Matrix.CreateTranslation(badge.Left, badge.Top)))
                            {
                                context.DrawGeometry(drawingPalette.ClipForeground, null, clipMaskBadgeIcon);
                            }
                        }
                    }
                    var textLeft = maskBadge?.Right + 4 ?? Math.Max(rectangle.Left, HeaderWidth) + 6;
                    if (rectangle.Right - 3 > textLeft && rectangle.Height >= 10)
                    {
                        var text = clip.SubtitleId is { } cueId ? cuesById[cueId].Text.Replace('\n', ' ') : clip.Name;
                        using (context.PushClip(new Rect(textLeft, rectangle.Top + 3, rectangle.Right - 3 - textLeft, rectangle.Height - 6)))
                        {
                            // Sub-pixel anti-aliasing on Windows can cause the Clip tags in the transparent cache to lack strokes.
                            using var textOptions = context.PushTextOptions(new() { TextRenderingMode = TextRenderingMode.Antialias });
                            DrawText(context, text, new(textLeft, rectangle.Y + 3), drawingPalette.ClipForeground, 11);
                        }
                    }
                }
            }
        }
    }

    private void DrawEffectClip(DrawingContext context, ProjectLayer source, ProjectLayer layer, TimelineEffectClip block,
        Dictionary<AnimationTrackTarget, AnimationTrack> tracks)
    {
        if (GetEffectClipRectangle(block.Id) is not { } rectangle ||
            rectangle.Bottom < RulerHeight || rectangle.Top > Bounds.Height ||
            rectangle.Right < HeaderWidth || rectangle.Left > Bounds.Width)
        {
            return;
        }
        var active = SelectedEffectClipId == block.Id;
        using var bounds = context.PushClip(rectangle.Intersect(BodyRectangle()));
        using var opacity = context.PushOpacity(block.IsEnabled ? 1 : 0.45);
        context.DrawRectangle(active ? drawingPalette.SelectedTrack : drawingPalette.Track,
            active ? new Pen(drawingPalette.ActiveClipBorder, 1.5) : drawingPalette.Grid,
            rectangle.Deflate(new Thickness(0, 1)), 3, 3);
        if (!block.Id.InstanceId.HasValue && CurveRectangle(layer.Id, block.Id.Target) is { } curve)
        {
            DrawEffects(context, source, layer, DisplayedTrack(layer, block.Id.Target, tracks), curve, block.IsCollapsed);
        }
        var visible = rectangle.Intersect(BodyRectangle());
        var textLeft = visible.Left + 4;
        if (GetEffectClipExpanderRectangle(block.Id) is { } button)
        {
            DrawExpander(context, button, block.IsCollapsed);
            textLeft = button.Right + 2;
        }
        if (visible.Right > textLeft + 2)
        {
            DrawCenteredText(context, block.Title, new(textLeft, rectangle.Top, visible.Right - textLeft - 2, 20),
                drawingPalette.Foreground, 11);
        }
    }

    private void DrawTrackHeaders(DrawingContext context)
    {
        TrackHeaderDrawingBuildCount++;
        DrawAudioTrackHeaders(context);
        var foreground = drawingPalette.Foreground;
        foreach (var row in rows)
        {
            var y = RowY(row);
            if (y + row.Height < RulerHeight || y > Bounds.Height)
            {
                continue;
            }

            using (context.PushClip(new Rect(0, RulerHeight, HeaderWidth, Math.Max(0, Bounds.Height - RulerHeight))))
            {
                context.DrawRectangle(row.TrackId == selectedTrack && selectedTrack.HasValue
                        ? drawingPalette.SelectedTrack : drawingPalette.Track, null,
                    new(0, y, HeaderWidth, row.Height));
                var headerY = TrackHeaderContentY(row);
                DrawExpander(context, TimelineRow.ExpanderRectangle(headerY), row.IsCollapsed);

                var nameRectangle = GetTrackHeaderNameRectangle(headerY);
                using (context.PushClip(nameRectangle))
                {
                    DrawCenteredText(context, row.Name, nameRectangle, foreground, 11);
                }
                DrawTrackHeaderButtons(context, row, headerY);
                if (row.StyleBadgeRectangle(headerY, HeaderWidth) is { } badge)
                {
                    using (context.PushOpacity(row.AutoApplyStyle ? 1 : 0.5))
                    {
                        context.DrawRectangle(drawingPalette.StyleBadge, null, badge, 3, 3);
                        using (context.PushClip(badge.Deflate(new Thickness(4, 0))))
                        {
                            DrawCenteredText(context, row.StylePresetName!, badge.Deflate(new Thickness(4, 0)), foreground, 10);
                        }
                    }
                }
            }
        }
    }

    private void DrawTimelineRuler(DrawingContext context)
    {
        context.DrawRectangle(drawingPalette.Surface, null,
            new(0, 0, Bounds.Width, RulerHeight));
        context.DrawLine(drawingPalette.Grid, new(HeaderWidth - 0.5, 0), new(HeaderWidth - 0.5, Bounds.Height));
        var step = TimelineTimeScale.MajorStep(PixelsPerSecond);
        var minor = Seconds(TimelineTimeScale.MinorStep(PixelsPerSecond));
        var minorTicksPerMajor = Math.Round(step / minor);
        for (var index = Math.Ceiling(ViewStart / minor); index * minor <= ViewStart + VisibleDuration; index++)
        {
            var tick = index * minor;
            var x = X(tick);
            if (x >= HeaderWidth && index % minorTicksPerMajor != 0)
            {
                context.DrawLine(gridPens.TimeGrid, new(x, RulerHeight - 3), new(x, RulerHeight));
            }
        }
        for (var index = Math.Ceiling(ViewStart / step); index * step <= ViewStart + VisibleDuration; index++)
        {
            var tick = index * step;
            var x = X(tick);
            if (x >= HeaderWidth)
            {
                context.DrawLine(gridPens.TimeGrid, new(x, RulerHeight - 6), new(x, Bounds.Height));
                DrawText(context, TimelineTimeScale.Label(tick, step), new(x + 3, 2), drawingPalette.Foreground, 10);
            }
        }
    }
}
