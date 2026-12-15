using System.Diagnostics;
using AegiNext.Media.Analysis;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Controls;

public sealed partial class SubtitleTimelineControl
{
    private const int SYNCHRONOUS_SPECTRUM_PIXEL_LIMIT = 4096;
    private readonly TimelineSpectrumBitmapLayer detailSpectrumLayer = new();
    private readonly TimelineSpectrumBitmapLayer overviewSpectrumLayer = new();
    private readonly List<Visual> spectrumVisibilityAncestors = [];
    private uint[] spectrumColors = [];
    private bool spectrumAttached;
    private bool spectrumDisposed;
    private (TimelineSpectrumBitmapLayer Layer, SpectrogramData Data, uint[] Colors, CancellationTokenSource Cancellation)? spectrumWork;
    private TaskCompletionSource? spectrumCompletion;
    private SpectrogramData? spectrum => detailSpectrumLayer.Source;
    private WriteableBitmap? spectrumBitmap => detailSpectrumLayer.Bitmap;
    private WriteableBitmap? spectrumOverviewBitmap => overviewSpectrumLayer.Bitmap;

    internal SpectrogramData? DisplayedSpectrum => detailSpectrumLayer.DisplayedSource;
    internal SpectrogramData? DisplayedSpectrumOverview => overviewSpectrumLayer.DisplayedSource;
    internal long SpectrumBitmapBuildCount => detailSpectrumLayer.BuildCount;
    internal long SpectrumOverviewBitmapBuildCount => overviewSpectrumLayer.BuildCount;
    internal Task SpectrumDrawingCompletion => spectrumCompletion?.Task ?? Task.CompletedTask;

    private void AttachSpectrumDrawing()
    {
        if (spectrumDisposed)
        {
            return;
        }
        spectrumAttached = true;
        foreach (var visual in this.GetSelfAndVisualAncestors())
        {
            spectrumVisibilityAncestors.Add(visual);
            visual.PropertyChanged += OnSpectrumVisibilityChanged;
        }
        UpdateSpectrumBitmaps();
    }

    private void DetachSpectrumDrawing()
    {
        spectrumAttached = false;
        foreach (var visual in spectrumVisibilityAncestors)
        {
            visual.PropertyChanged -= OnSpectrumVisibilityChanged;
        }
        spectrumVisibilityAncestors.Clear();
        UpdateSpectrumBitmaps();
    }

    private void OnSpectrumVisibilityChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty)
        {
            UpdateSpectrumBitmaps();
        }
    }

    /// <summary>Receive the latest spectrum data, and retain the displayed images until the corresponding new bitmaps are ready.</summary>
    public void SetSpectrogram(SpectrogramData? value, SpectrogramData? overview = null)
    {
        if (spectrumDisposed || ReferenceEquals(spectrum, value) && ReferenceEquals(overviewSpectrumLayer.Source, overview))
        {
            return;
        }

        var waveformChanged = !ReferenceEquals(spectrum, value) && waveformOverview is null &&
            (spectrum is { Waveform.IsEmpty: false } || value is { Waveform.IsEmpty: false });
        var removingImage = value is null && DisplayedSpectrum is not null || overview is null && DisplayedSpectrumOverview is not null;
        detailSpectrumLayer.SetSource(value);
        overviewSpectrumLayer.SetSource(overview);
        if (waveformChanged)
        {
            waveformGeometryDirty = true;
        }
        if (waveformChanged || removingImage)
        {
            InvalidateAudioDrawing();
        }
        UpdateSpectrumBitmaps();
    }

    private void InvalidateAudioDrawing()
    {
        audioDrawing.Dispose();
        InvalidateVisual();
    }

    private void UpdateSpectrumBitmaps()
    {
        var visible = spectrumAttached && IsEffectivelyVisible && IsSpectrumVisible && !spectrumDisposed;
        if (spectrumWork is { } work && (!visible || !ReferenceEquals(work.Layer.Source, work.Data) ||
            !ReferenceEquals(work.Colors, spectrumColors)))
        {
            work.Cancellation.Cancel();
        }
        if (!visible)
        {
            if (DisplayedSpectrum is not null || DisplayedSpectrumOverview is not null)
            {
                InvalidateAudioDrawing();
            }
            detailSpectrumLayer.Dispose();
            overviewSpectrumLayer.Dispose();
            if (!spectrumWork.HasValue)
            {
                spectrumCompletion?.TrySetResult();
            }
            return;
        }

        while (true)
        {
            var needsOverview = overviewSpectrumLayer.NeedsBitmap(spectrumColors);
            var needsDetail = detailSpectrumLayer.NeedsBitmap(spectrumColors);
            if ((!needsOverview && !needsDetail) ||
                (!overviewSpectrumLayer.HasOldColors(spectrumColors) && !detailSpectrumLayer.HasOldColors(spectrumColors)))
            {
                var overviewReady = overviewSpectrumLayer.Publish();
                var detailReady = detailSpectrumLayer.Publish();
                if (overviewReady || detailReady)
                {
                    InvalidateAudioDrawing();
                }
            }
            if (spectrumWork.HasValue)
            {
                return;
            }
            if (!needsDetail && !needsOverview)
            {
                spectrumCompletion?.TrySetResult();
                return;
            }
            var layer = needsOverview ? overviewSpectrumLayer : detailSpectrumLayer;
            var data = layer.Source!;
            if (data.Levels.Length <= SYNCHRONOUS_SPECTRUM_PIXEL_LIMIT)
            {
                layer.Prepare(data, spectrumColors, CreateSpectrogramBitmap(data, spectrumColors, CancellationToken.None));
                continue;
            }

            var cancellation = new CancellationTokenSource();
            spectrumWork = (layer, data, spectrumColors, cancellation);
            if (spectrumCompletion is null || spectrumCompletion.Task.IsCompleted)
            {
                spectrumCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            _ = BuildSpectrumAsync(layer, data, spectrumColors, cancellation);
            return;
        }
    }

    private async Task BuildSpectrumAsync(TimelineSpectrumBitmapLayer layer, SpectrogramData data, uint[] colors,
        CancellationTokenSource cancellation)
    {
        var completion = spectrumCompletion!;
        var token = cancellation.Token;
        WriteableBitmap? waitingForUi = null;
        using var releaseOnCancellation = token.Register(() => Interlocked.Exchange(ref waitingForUi, null)?.Dispose());
        Exception? failure = null;
        try
        {
            var bitmap = await Task.Run(() => CreateSpectrogramBitmap(data, colors, token), token).ConfigureAwait(false);
            Interlocked.Exchange(ref waitingForUi, bitmap);
            if (token.IsCancellationRequested)
            {
                Interlocked.Exchange(ref waitingForUi, null)?.Dispose();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            failure = error;
        }

        try
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                var current = !token.IsCancellationRequested && ReferenceEquals(layer.Source, data) &&
                    ReferenceEquals(spectrumColors, colors);
                spectrumWork = null;
                if (current && failure is not null)
                {
                    ReportSpectrumFailure(completion, failure);
                    return;
                }
                if (current && Interlocked.Exchange(ref waitingForUi, null) is { } ready)
                {
                    layer.Prepare(data, colors, ready);
                }
                UpdateSpectrumBitmaps();
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            completion.TrySetResult();
        }
        catch (Exception error)
        {
            ReportSpectrumFailure(completion, error);
        }
        finally
        {
            Interlocked.Exchange(ref waitingForUi, null)?.Dispose();
            cancellation.Dispose();
        }
    }

    private static void ReportSpectrumFailure(TaskCompletionSource completion, Exception error)
    {
        Trace.TraceError("Spectrum bitmap conversion failed: {0}", error);
        if (completion.TrySetException(error))
        {
            _ = completion.Task.Exception;
        }
    }

    private static unsafe WriteableBitmap CreateSpectrogramBitmap(SpectrogramData data, uint[] colors, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var bitmap = new WriteableBitmap(new(data.Width, data.Height), new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        try
        {
            using var target = bitmap.Lock();
            var levels = data.Levels.Span;
            for (var y = 0; y < data.Height; y++)
            {
                token.ThrowIfCancellationRequested();
                var row = new Span<uint>((void*)(target.Address + y * target.RowBytes), data.Width);
                var source = levels.Slice((data.Height - 1 - y) * data.Width, data.Width);
                for (var x = 0; x < row.Length; x++)
                {
                    row[x] = colors[source[x]];
                }
            }
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private void DrawSpectrograms(DrawingContext context, Rect body)
    {
        var start = Math.Max(0, ViewStart);
        var end = ViewStart + VisibleDuration;
        if (waveformMediaDuration is { } mediaDuration)
        {
            end = Math.Min(end, Seconds(mediaDuration));
        }
        var detail = DisplayedSpectrum;
        if (DisplayedSpectrumOverview is { } overview && spectrumOverviewBitmap is { } overviewBitmap)
        {
            var overviewStart = Math.Max(start, Seconds(overview.Start));
            var overviewEnd = Math.Min(end, Seconds(overview.End));
            if (detail is null || spectrumBitmap is null || Seconds(detail.Start) > overviewStart || Seconds(detail.End) < overviewEnd)
            {
                DrawSpectrogram(context, body, overview, overviewBitmap, overviewStart, overviewEnd);
            }
        }
        if (detail is not null && spectrumBitmap is { } detailBitmap)
        {
            DrawSpectrogram(context, body, detail, detailBitmap, Math.Max(start, Seconds(detail.Start)), Math.Min(end, Seconds(detail.End)));
        }
    }

    private void DrawSpectrogram(DrawingContext context, Rect body, SpectrogramData data, WriteableBitmap bitmap,
        double start, double end)
    {
        if (end <= start)
        {
            return;
        }
        var step = Seconds(data.ColumnDuration);
        var left = (start - Seconds(data.Start)) / step;
        var columns = (end - start) / step;
        using var interpolation = context.PushRenderOptions(new() { BitmapInterpolationMode = BitmapInterpolationMode.None });
        context.DrawImage(bitmap, new Rect(left, 0, columns, data.Height),
            new Rect(X(start), body.Top, (end - start) * PixelsPerSecond, body.Height));
    }
}
