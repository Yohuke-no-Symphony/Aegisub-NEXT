using AegiNext.Core.Timing;
using AegiNext.Media.Analysis;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AegiNext.Desktop.Controls;

public sealed partial class SubtitleTimelineControl
{
    private const int WAVEFORM_TILE_COLUMNS = 128;
    private const int WAVEFORM_TILE_COUNT = 64;
    private const int SINGLE_PATH_PHASE_CHANGES = 2;
    private const long MAX_GLOBAL_WAVEFORM_COLUMN = 1L << 50;
    private WaveformData? waveform;
    private WaveformData? waveformOverview;
    private MediaTime? waveformMediaDuration;
    private readonly TimelineWaveformTile[] waveformTiles = new TimelineWaveformTile[WAVEFORM_TILE_COUNT];
    private bool waveformGeometryDirty = true;
    private double waveformProjectionTop;
    private double waveformProjectionHeight;
    private double waveformProjectionPhase;
    private double waveformProjectionScale;
    private double waveformProjectionRenderScaling;
    private double waveformProjectionTimeOrigin;
    private long waveformProjectionFirstColumn;
    private int successiveWaveformPhaseChanges;

    internal long WaveformColumnAggregationCount { get; private set; }
    internal long WaveformGeometryBuildCount { get; private set; }

    private void ReleaseWaveformDrawing()
    {
        Array.Clear(waveformTiles);
        waveformGeometryDirty = true;
    }

    /// <summary>Receive independent local peak values, global backtrack peak values, and audio range, without changing the playback head or project snapshot.</summary>
    public void SetWaveform(WaveformData? detail, WaveformData? overview, MediaTime mediaDuration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(mediaDuration, MediaTime.Zero);
        if (ReferenceEquals(waveform, detail) && ReferenceEquals(waveformOverview, overview) &&
            waveformMediaDuration == mediaDuration)
        {
            return;
        }

        waveform = detail;
        waveformOverview = overview;
        waveformMediaDuration = mediaDuration;
        ReleaseWaveformDrawing();
        audioDrawing.Dispose();
        InvalidateVisual();
    }

    private void DrawWaveform(DrawingContext context, Rect body)
    {
        var mediaEnd = Seconds(waveformMediaDuration ?? spectrum?.Duration ?? MediaTime.Zero);
        if (body.Width <= 0 || body.Height <= 0 || mediaEnd <= ViewStart ||
            waveform is null && waveformOverview is null && (spectrum is null || spectrum.Waveform.IsEmpty))
        {
            return;
        }

        var host = TopLevel.GetTopLevel(this);
        var scaling = host?.RenderScaling ?? 1;
        var origin = host is null ? 0 : this.TranslatePoint(new(0, 0), host)?.X ?? 0;
        var deviceLeft = (body.Left + origin) * scaling;
        var firstInset = deviceLeft - Math.Floor(deviceLeft);
        var deviceWidth = firstInset + (Math.Min(body.Right, X(mediaEnd)) - body.Left) * scaling;
        var width = (int)Math.Ceiling(deviceWidth);
        if (width <= 0)
        {
            return;
        }

        var pixelsPerSecond = PixelsPerSecond * scaling;
        var timeOrigin = ViewStart * pixelsPerSecond >= MAX_GLOBAL_WAVEFORM_COLUMN ? ViewStart : 0;
        var projectedStart = (ViewStart - timeOrigin) * pixelsPerSecond - firstInset;
        var firstColumn = (long)Math.Floor(projectedStart);
        var phase = projectedStart - firstColumn;
        var projectionChanged = waveformGeometryDirty || !waveformProjectionTop.Equals(body.Top) || !waveformProjectionHeight.Equals(body.Height) ||
            !waveformProjectionScale.Equals(pixelsPerSecond) || !waveformProjectionRenderScaling.Equals(scaling) ||
            !waveformProjectionTimeOrigin.Equals(timeOrigin);
        if (projectionChanged || !waveformProjectionPhase.Equals(phase))
        {
            successiveWaveformPhaseChanges = projectionChanged ? 0 : Math.Min(successiveWaveformPhaseChanges + 1, SINGLE_PATH_PHASE_CHANGES);
            Array.Clear(waveformTiles);
            waveformGeometryDirty = false;
            waveformProjectionTop = body.Top;
            waveformProjectionHeight = body.Height;
            waveformProjectionScale = pixelsPerSecond;
            waveformProjectionRenderScaling = scaling;
            waveformProjectionPhase = phase;
            waveformProjectionTimeOrigin = timeOrigin;
        }
        else if (waveformProjectionFirstColumn != firstColumn)
        {
            successiveWaveformPhaseChanges = 0;
        }
        waveformProjectionFirstColumn = firstColumn;

        var endColumn = firstColumn + width;
        var tileStart = firstColumn;
        while (tileStart < endColumn)
        {
            var alignedStart = tileStart & ~(WAVEFORM_TILE_COLUMNS - 1L);
            var tileEnd = successiveWaveformPhaseChanges == SINGLE_PATH_PHASE_CHANGES
                ? endColumn : Math.Min(alignedStart + WAVEFORM_TILE_COLUMNS, endColumn);
            var leftInset = tileStart == firstColumn ? firstInset : 0;
            var rightInset = tileEnd == endColumn ? width - deviceWidth : 0;
            ref var tile = ref waveformTiles[(int)((alignedStart / WAVEFORM_TILE_COLUMNS) & (WAVEFORM_TILE_COUNT - 1))];
            if (tile.Start != tileStart || tile.End != tileEnd || !tile.LeftInset.Equals(leftInset) ||
                !tile.RightInset.Equals(rightInset))
            {
                tile = new(tileStart, tileEnd, leftInset, rightInset,
                    BuildWaveformTile(body, tileStart, tileEnd, leftInset, rightInset, mediaEnd));
            }
            if (tile.Geometry is { } geometry)
            {
                var x = body.Left + (tileStart - firstColumn - firstInset) / scaling;
                using var transform = context.PushTransform(Matrix.CreateTranslation(x, 0));
                context.DrawGeometry(waveformBrush, null, geometry);
            }
            tileStart = tileEnd;
        }
    }

    private StreamGeometry? BuildWaveformTile(Rect body, long firstColumn, long endColumn, double leftInset,
        double rightInset, double mediaEnd)
    {
        var geometry = new StreamGeometry();
        using var drawing = geometry.Open();
        var scaling = waveformProjectionRenderScaling;
        var detailStart = waveform is null ? double.PositiveInfinity : Seconds(waveform.Start);
        var detailEnd = waveform is null ? double.NegativeInfinity : Seconds(waveform.End);
        var runLeft = 0d;
        var runRight = 0d;
        var runTop = 0d;
        var runBottom = 0d;
        var hasRun = false;
        var hasPeaks = false;
        WaveformColumnAggregationCount += endColumn - firstColumn;
        WaveformGeometryBuildCount++;
        for (var column = firstColumn; column < endColumn; column++)
        {
            var columnLeft = column == firstColumn ? leftInset : 0;
            var columnRight = column == endColumn - 1 ? 1 - rightInset : 1;
            var start = Math.Max(0, waveformProjectionTimeOrigin +
                (column + waveformProjectionPhase + columnLeft) / waveformProjectionScale);
            var end = Math.Min(mediaEnd, waveformProjectionTimeOrigin +
                (column + waveformProjectionPhase + columnRight) / waveformProjectionScale);
            var minimum = float.PositiveInfinity;
            var maximum = float.NegativeInfinity;
            var localStart = Math.Max(start, detailStart);
            var localEnd = Math.Min(end, detailEnd);
            if (localEnd > localStart)
            {
                AggregateWaveform(waveform!, localStart, localEnd, ref minimum, ref maximum);
                AggregateWaveformOverview(start, localStart, ref minimum, ref maximum);
                AggregateWaveformOverview(localEnd, end, ref minimum, ref maximum);
            }
            else
            {
                AggregateWaveformOverview(start, end, ref minimum, ref maximum);
            }

            if (!float.IsFinite(minimum))
            {
                EndRun();
                continue;
            }

            var top = body.Center.Y - Math.Clamp(maximum * audioAnalysisDisplay.WaveformGain, -1, 1) * body.Height * 0.4;
            var bottom = body.Center.Y - Math.Clamp(minimum * audioAnalysisDisplay.WaveformGain, -1, 1) * body.Height * 0.4;
            if (bottom - top < 1 / scaling)
            {
                var middle = (top + bottom) / 2;
                top = middle - 0.5 / scaling;
                bottom = middle + 0.5 / scaling;
            }
            if (!hasRun || !runTop.Equals(top) || !runBottom.Equals(bottom))
            {
                EndRun();
                runLeft = (column - firstColumn + columnLeft) / scaling;
                runTop = top;
                runBottom = bottom;
                hasRun = true;
                hasPeaks = true;
            }
            runRight = (column - firstColumn + columnRight) / scaling;
        }
        EndRun();
        return hasPeaks ? geometry : null;

        void EndRun()
        {
            if (hasRun)
            {
                drawing.BeginFigure(new(runLeft, runTop));
                drawing.LineTo(new(runRight, runTop));
                drawing.LineTo(new(runRight, runBottom));
                drawing.LineTo(new(runLeft, runBottom));
                drawing.EndFigure(true);
                hasRun = false;
            }
        }
    }

    private void AggregateWaveformOverview(double start, double end, ref float minimum, ref float maximum)
    {
        if (end <= start)
        {
            return;
        }

        if (waveformOverview is { } overview)
        {
            AggregateWaveform(overview, start, end, ref minimum, ref maximum);
        }
        else if (spectrum is { } fallback && !fallback.Waveform.IsEmpty)
        {
            AggregateWaveformBuckets(fallback.Waveform.Span, Seconds(fallback.Start), Seconds(fallback.ColumnDuration),
                fallback.Width, start, end, ref minimum, ref maximum);
        }
    }

    private static void AggregateWaveform(WaveformData value, double start, double end, ref float minimum, ref float maximum)
    {
        AggregateWaveformBuckets(value.Peaks.Span, Seconds(value.Start),
            value.SamplesPerBucket / (double)value.PcmSampleRate, value.BucketCount, start, end, ref minimum, ref maximum);
    }

    private static void AggregateWaveformBuckets(ReadOnlySpan<float> peaks, double start, double bucketDuration, int bucketCount,
        double rangeStart, double rangeEnd, ref float minimum, ref float maximum)
    {
        var end = start + bucketDuration * bucketCount;
        rangeStart = Math.Max(start, rangeStart);
        rangeEnd = Math.Min(end, rangeEnd);
        if (rangeEnd <= rangeStart)
        {
            return;
        }

        var first = Math.Clamp((int)Math.Floor((rangeStart - start) / bucketDuration), 0, bucketCount);
        var last = Math.Clamp((int)Math.Ceiling((rangeEnd - start) / bucketDuration), 0, bucketCount);
        for (var index = first; index < last; index++)
        {
            minimum = Math.Min(minimum, peaks[index * 2]);
            maximum = Math.Max(maximum, peaks[index * 2 + 1]);
        }
    }
}
