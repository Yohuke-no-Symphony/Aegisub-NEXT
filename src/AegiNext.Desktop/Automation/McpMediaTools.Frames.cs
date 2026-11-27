using System.Globalization;
using System.Text.Json;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Workspace;
using AegiNext.Mcp.Protocol;
using AegiNext.Media.Decoding;
using AegiNext.Media.Preview;
using AegiNext.Rendering.Projects;
using SkiaSharp;

namespace AegiNext.Desktop.Automation;

internal sealed partial class McpMediaTools
{
    private const int MAX_FRAME_COUNT = 6;
    private const int INLINE_IMAGE_BYTES = 512 * 1024;

    private static async Task<McpToolResult> CaptureFramesAsync(WorkbenchSession session, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var source = session.CaptureMcpMediaSource();
        var stream = RequireVideo(source);
        var times = ReadFrameTimes(arguments, source);
        var includeSubtitles = arguments.TryGetProperty("includeSubtitles", out var include);
        if (includeSubtitles && include.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw InvalidArguments("includeSubtitles must be a boolean.");
        }

        using var artifacts = new McpMediaArtifactBatch(source.ArtifactRoot);
        var result = await Task.Run(() => WriteFrames(source, stream, times,
            includeSubtitles && include.GetBoolean(), artifacts, cancellationToken), cancellationToken);
        session.VerifyMcpMediaSource(source);
        artifacts.Publish(cancellationToken);
        return result;
    }

    private static MediaTime[] ReadFrameTimes(JsonElement arguments, McpMediaSource source)
    {
        var hasTime = arguments.TryGetProperty("timeUs", out var time);
        var hasTimes = arguments.TryGetProperty("timesUs", out var times);
        if (hasTime || hasTimes)
        {
            if (hasTime && hasTimes || arguments.TryGetProperty("subtitleId", out _) || arguments.TryGetProperty("startTimeUs", out _) ||
                arguments.TryGetProperty("endTimeUs", out _) || arguments.TryGetProperty("sampleCount", out _))
            {
                throw InvalidArguments("Choose a single time, a list of times, or a range to sample.");
            }

            MediaTime[] selected = hasTime ? [ReadTime(time, "timeUs")] : ReadFrameTimeList(times);
            if (selected.Any(value => value >= source.Duration))
            {
                throw InvalidArguments("Every frame time must be inside the bound media.");
            }

            return selected;
        }

        var range = ReadRange(arguments, source.Document, source.Duration);
        var count = ReadInt(arguments, "sampleCount", 3, 1, MAX_FRAME_COUNT);
        return Enumerable.Range(0, count).Select(index => range.Start + range.Duration * (2 * index + 1) / (2 * count)).ToArray();
    }

    private static MediaTime[] ReadFrameTimeList(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() is < 1 or > MAX_FRAME_COUNT)
        {
            throw InvalidArguments($"timesUs must contain 1 to {MAX_FRAME_COUNT} timestamps.");
        }

        return value.EnumerateArray().Select(time => ReadTime(time, "timesUs")).ToArray();
    }

    private static McpToolResult WriteFrames(McpMediaSource source, int stream, MediaTime[] times, bool includeSubtitles,
        McpMediaArtifactBatch artifacts, CancellationToken cancellationToken)
    {
        var frames = new List<McpCapturedFrame>(times.Length);
        var images = new List<McpImage>(times.Length);
        var remainingInline = INLINE_IMAGE_BYTES;
        using var navigator = VideoFrameNavigator.Open(source.SourcePath, stream, new()
        {
            Mode = VideoDecodeMode.Software
        }, cancellationToken);
        using var converter = new SdrVideoConverter();
        using var renderer = includeSubtitles ? new ProjectSceneRenderer(new DirectoryProjectAssetResolver(source.ProjectDirectory), source.Fonts) : null;
        using var srgb = SKColorSpace.CreateSrgb();
        for (var i = 0; i < times.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var requested = times[i];
            using var decoded = navigator.SeekFrame(source.Mapping.ToMediaTime(requested), cancellationToken);
            if (decoded is null || decoded.IsBeforeFirst)
            {
                throw new McpOperationException("frame_unavailable", "No video frame is available at a requested project time.");
            }

            var frame = converter.Convert(decoded.Frame, cancellationToken);
            var rowBytes = checked(frame.Width * 4);
            var pixels = renderer is null ? frame.Pixels : new ReadOnlyMemory<byte>(renderer.ComposePreview(source.Document,
                requested, frame.Pixels.Span, frame.Width, frame.Height, rowBytes, frame.Width, frame.Height, cancellationToken));
            var imageInfo = new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Opaque, srgb);
            using var image = SKImage.FromPixelCopy(imageInfo, pixels.Span, rowBytes);
            using var png = image?.Encode(SKEncodedImageFormat.Png, 100)
                ?? throw new McpOperationException("frame_encoding_failed", "Could not encode the captured frame as PNG.");
            var filename = "frame-" + (i + 1).ToString("D2", CultureInfo.InvariantCulture) + ".png";
            int? imageIndex = null;
            if (png.Size <= remainingInline)
            {
                imageIndex = images.Count;
                images.Add(new("image/png", png.ToArray()));
                remainingInline -= checked((int)png.Size);
            }

            using var output = File.Open(artifacts.Stage(filename), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            png.SaveTo(output);
            frames.Add(new(artifacts.GetPublishedPath(filename), ToMicroseconds(requested),
                ToMicroseconds(source.Mapping.ToProjectTime(decoded.Time)), frame.Width, frame.Height, imageIndex));
        }

        var result = McpToolResult.From(new { Frames = frames });
        return result with { Images = images.Count == 0 ? null : images.ToArray() };
    }
}
