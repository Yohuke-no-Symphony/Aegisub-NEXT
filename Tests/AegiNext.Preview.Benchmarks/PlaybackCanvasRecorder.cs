using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controllers;
using AegiNext.Media.Audio;
using AegiNext.Media.Preview;

namespace AegiNext.Preview.Benchmarks;

internal sealed class PlaybackCanvasRecorder(VideoPreviewController controller, HashSet<MediaTime> expected)
{
    private readonly ConditionalWeakTable<SdrVideoFrame, VideoPreviewSnapshot> deliveries = new();
    private readonly ConcurrentDictionary<MediaTime, long> published = new();
    private readonly ConcurrentDictionary<MediaTime, PlaybackCanvasSample> drawn = new();
    private readonly long origin = Stopwatch.GetTimestamp();
    private readonly string initialPipeline = controller.PipelineDiagnostics;
    private string? windowsRenderer;
    private int rendererChecked;

    internal int DistinctDraws => drawn.Count;

    internal void RecordDelivery(object? sender, VideoPreviewUpdate update)
    {
        if (update.Frame is not { } frame || update.IsTransientPreview ||
            update.Snapshot.PresentedFrameTime is not { } pts || !expected.Contains(pts))
        {
            return;
        }
        var timestamp = Stopwatch.GetTimestamp();
        deliveries.AddOrUpdate(frame, update.Snapshot);
        if (update.BackgroundFrame is { } background && !ReferenceEquals(frame, background))
        {
            deliveries.AddOrUpdate(background, update.Snapshot);
        }
        published.TryAdd(pts, timestamp);
    }

    internal void RecordDraw(SdrVideoFrame frame, string path)
    {
        var timestamp = Stopwatch.GetTimestamp();
        if (!deliveries.TryGetValue(frame, out var delivery) || delivery.PresentedFrameTime is not { } pts ||
            drawn.ContainsKey(pts))
        {
            return;
        }
        var state = controller.Snapshot;
        var audio = controller.AudioClock;
        if (OperatingSystem.IsWindows() && Interlocked.Exchange(ref rendererChecked, 1) == 0)
        {
            windowsRenderer = PlaybackCanvasPlatform.ReadCurrentAngleRenderer();
        }
        var audioActive = state.AudioAvailable && state.AudioError is null && audio is { Quality: not AudioClockQuality.UNAVAILABLE };
        drawn.TryAdd(pts, new(pts.ToString(), path, frame.Width, frame.Height, timestamp,
            Stopwatch.GetElapsedTime(origin, timestamp).TotalMilliseconds, audio?.Quality.ToString(), audio?.Backend,
            audioActive ? Milliseconds(state.Position - pts) : null));
    }

    internal object Report(string scenario)
    {
        var frames = drawn.Values.OrderBy(frame => frame.Timestamp).ToArray();
        var intervals = frames.Zip(frames.Skip(1), (previous, next) => next.ElapsedMs - previous.ElapsedMs);
        var offsets = frames.Where(frame => frame.AudioMinusFramePtsMs.HasValue)
            .Select(frame => frame.AudioMinusFramePtsMs!.Value);
        return new
        {
            Scene = scenario, Expected = expected.Count, DistinctPublished = published.Count,
            DistinctDrawn = frames.Length, Dropped = expected.Count - frames.Length,
            PipelineBeforePlayback = initialPipeline, PipelineAfterPlayback = controller.PipelineDiagnostics,
            Paths = frames.GroupBy(frame => frame.Path).ToDictionary(group => group.Key, group => group.Count()), WindowsAngleRenderer = windowsRenderer,
            IntervalMs = Percentiles(intervals), AbsoluteAudioOffsetMs = Percentiles(offsets.Select(Math.Abs)),
            DeliveryToDrawMs = Percentiles(drawn.Select(pair => Stopwatch.GetElapsedTime(published[pair.Key], pair.Value.Timestamp).TotalMilliseconds)),
            MissingPts = expected.Except(drawn.Keys).Order().Select(pts => pts.ToString()).ToArray(), Frames = frames
        };
    }

    private static double Milliseconds(MediaTime time) => 1000d * time.Numerator / time.Denominator;

    private static object? Percentiles(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        if (sorted.Length == 0)
        {
            return null;
        }
        return new { P50 = sorted[(sorted.Length - 1) / 2], P95 = sorted[(int)Math.Ceiling(sorted.Length * 0.95) - 1], Max = sorted[^1] };
    }
}
