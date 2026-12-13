using System.Globalization;
using System.Text.Json;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Speech;
using AegiNext.Desktop.Workspace;
using AegiNext.Mcp.Protocol;
using AegiNext.Media.Probing;
using AegiNext.Media.Processes;

namespace AegiNext.Desktop.Automation;

internal sealed partial class McpMediaTools
{
    private const int MAX_INLINE_AUDIO_SECONDS = 30;
    private static readonly TimeSpan mediaToolTimeout = TimeSpan.FromHours(24);

    private static bool ReadInlineDelivery(JsonElement arguments, string defaultDelivery, MediaTime duration)
    {
        var delivery = ReadString(arguments, "delivery", defaultDelivery);
        if (delivery is not ("inline" or "path"))
        {
            throw InvalidArguments("Choose inline or path delivery.");
        }
        if (delivery == "inline" && duration > new MediaTime(MAX_INLINE_AUDIO_SECONDS))
        {
            throw InvalidArguments($"Inline audio including context cannot exceed {MAX_INLINE_AUDIO_SECONDS} seconds. Shorten the range or request path delivery.");
        }
        return delivery == "inline";
    }

    private static async Task<McpAudio> ReadInlineWavAsync(string path, CancellationToken token) =>
        new("audio/wav", await File.ReadAllBytesAsync(path, token).ConfigureAwait(false));

    private static async Task<McpToolResult> ExtractMediaAsync(WorkbenchSession session, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var source = session.CaptureMcpMediaSource();
        var target = ReadRange(arguments, source.Document, source.Duration);
        var before = arguments.TryGetProperty("paddingBeforeUs", out var left) ? ReadTime(left, "paddingBeforeUs") : MediaTime.Zero;
        var after = arguments.TryGetProperty("paddingAfterUs", out var right) ? ReadTime(right, "paddingAfterUs") : MediaTime.Zero;
        var padded = before > MediaTime.Zero || after > MediaTime.Zero;
        var range = padded ? new MediaTimeRange(
            before >= target.Start ? MediaTime.Zero : target.Start - before,
            after >= source.Duration - target.End ? source.Duration : target.End + after) : target;
        var format = ReadString(arguments, "format");
        if (format is not ("wav" or "mp4" or "both"))
        {
            throw InvalidArguments("format must be wav, mp4, or both.");
        }

        var inline = ReadInlineDelivery(arguments, "path", range.Duration);
        if (inline && format != "wav")
        {
            throw InvalidArguments("Inline delivery requires format wav. Use path delivery for mp4 or both.");
        }
        var wav = format is "wav" or "both";
        var mp4 = format is "mp4" or "both";
        if (wav)
        {
            RequireAudio(source);
        }
        if (mp4)
        {
            RequireVideo(source);
        }

        var ffmpeg = MediaToolchain.ResolveFfmpeg();
        await MediaToolchain.ValidateFfmpegAsync(ffmpeg, cancellationToken);
        if (inline)
        {
            return await ExtractInlineWavAsync(session, source, ffmpeg, target, range, cancellationToken);
        }

        using var artifacts = new McpMediaArtifactBatch(source.ArtifactRoot);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        if (wav)
        {
            const string AUDIO_FILE = "audio.wav";
            await WriteWavAsync(ffmpeg, source, range, artifacts.Stage(AUDIO_FILE), false, cancellationToken);
            files.Add("wav", artifacts.GetPublishedPath(AUDIO_FILE));
        }
        if (mp4)
        {
            const string VIDEO_FILE = "video.mp4";
            await WriteMp4Async(ffmpeg, source, range, artifacts.Stage(VIDEO_FILE), cancellationToken);
            files.Add("mp4", artifacts.GetPublishedPath(VIDEO_FILE));
        }

        session.VerifyMcpMediaSource(source);
        var result = McpToolResult.From(new
        {
            StartTimeUs = ToMicroseconds(range.Start), EndTimeUs = ToMicroseconds(range.End),
            TargetStartTimeUs = padded ? ToMicroseconds(target.Start) : (long?)null,
            TargetEndTimeUs = padded ? ToMicroseconds(target.End) : (long?)null,
            Files = files
        });
        artifacts.Publish(cancellationToken);
        return result;
    }

    private static async Task<McpToolResult> ExtractInlineWavAsync(WorkbenchSession session, McpMediaSource source, string ffmpeg,
        MediaTimeRange target, MediaTimeRange range, CancellationToken cancellationToken)
    {
        using var scratch = new McpMediaArtifactBatch(session.ScratchDirectory);
        var path = scratch.Stage("audio.wav");
        await WriteWavAsync(ffmpeg, source, range, path, true, cancellationToken);
        var audio = await ReadInlineWavAsync(path, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        session.VerifyMcpMediaSource(source);
        var startTimeUs = ToMicroseconds(range.Start);
        var endTimeUs = ToMicroseconds(range.End);
        return McpToolResult.From(new
        {
            startTimeUs, endTimeUs, DurationUs = endTimeUs - startTimeUs,
            TargetStartTimeUs = ToMicroseconds(target.Start), TargetEndTimeUs = ToMicroseconds(target.End),
            SampleRate = SpeakerWaveFile.SAMPLE_RATE, Channels = 1, audio.MimeType
        }) with { Audio = audio };
    }

    internal static Task WriteWavAsync(string ffmpeg, McpMediaSource source, MediaTimeRange range, string outputPath,
        bool forRecognition, CancellationToken cancellationToken)
    {
        return WriteWavAsync(ffmpeg, source.SourcePath, RequireAudio(source), source.Mapping.ToMediaTime(range.Start),
            range.Duration, outputPath, forRecognition, cancellationToken);
    }

    internal static Task WriteWavAsync(string ffmpeg, string sourcePath, int audioIndex, MediaTime mediaStart,
        MediaTime duration, string outputPath, bool forRecognition, CancellationToken cancellationToken, Action<long>? reportProgress = null)
    {
        var arguments = CreateExcerptArguments(sourcePath, mediaStart, duration);
        arguments.AddRange(["-map", Stream(audioIndex), "-vn", "-c:a", forRecognition ? "pcm_s16le" : "pcm_s24le",
            "-af", "aresample=async=1:first_pts=0", "-rf64", "auto"]);
        if (forRecognition)
        {
            arguments.AddRange(["-ac", "1", "-ar", SpeakerWaveFile.SAMPLE_RATE.ToString(CultureInfo.InvariantCulture)]);
        }

        MediaToolProcessMonitor? monitor = null;
        if (reportProgress is not null)
        {
            arguments.AddRange(["-progress", "pipe:1", "-nostats"]);
            var durationUs = ToMicroseconds(duration);
            var completedUs = 0L;
            monitor = new(TimeSpan.FromMinutes(5), OnStandardOutputLine: line =>
            {
                const string OUT_TIME = "out_time_us=";
                if (!line.StartsWith(OUT_TIME, StringComparison.Ordinal) ||
                    !long.TryParse(line.AsSpan(OUT_TIME.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var timestamp))
                {
                    return false;
                }

                var completed = Math.Min(timestamp, durationUs);
                if (completed <= completedUs)
                {
                    return false;
                }

                completedUs = completed;
                reportProgress(completed);
                return true;
            });
        }

        return RunExcerptAsync(ffmpeg, arguments, outputPath, cancellationToken, monitor);
    }

    private static Task WriteMp4Async(string ffmpeg, McpMediaSource source, MediaTimeRange range, string outputPath,
        CancellationToken cancellationToken)
    {
        var arguments = CreateExcerptArguments(source.SourcePath, source.Mapping.ToMediaTime(range.Start), range.Duration);
        arguments.AddRange(["-map", Stream(RequireVideo(source)), "-c:v", "libx264", "-preset", "veryfast", "-crf", "20",
            "-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2", "-pix_fmt", "yuv420p", "-fps_mode", "passthrough", "-movflags", "+faststart"]);
        if (source.Binding.AudioStreamIndex is { } audio)
        {
            arguments.AddRange(["-map", Stream(audio), "-c:a", "aac"]);
        }
        else
        {
            arguments.Add("-an");
        }

        return RunExcerptAsync(ffmpeg, arguments, outputPath, cancellationToken);
    }

    private static List<string> CreateExcerptArguments(string sourcePath, MediaTime mediaStart, MediaTime duration)
    {
        return ["-nostdin", "-v", "error", "-xerror", "-abort_on", "empty_output_stream", "-protocol_whitelist", "file",
            "-seek_timestamp", "1", "-ss", FfmpegSeconds(mediaStart), "-i", sourcePath,
            "-t", FfmpegSeconds(duration), "-sn", "-dn", "-map_metadata", "-1", "-map_chapters", "-1"];
    }

    private static async Task RunExcerptAsync(string ffmpeg, List<string> arguments, string outputPath,
        CancellationToken cancellationToken, MediaToolProcessMonitor? monitor = null)
    {
        arguments.AddRange(["-n", outputPath]);
        var result = await MediaToolProcess.RunAsync(ffmpeg, arguments, mediaToolTimeout, 65536, 65536, cancellationToken,
            workingDirectory: null, captureStandardOutput: monitor is null, monitor: monitor).ConfigureAwait(false);
        var output = new FileInfo(outputPath);
        if (result.ExitCode != 0 || !output.Exists || output.Length == 0)
        {
            throw new McpOperationException("media_extraction_failed", $"FFmpeg could not extract the requested range. {result.StandardError.Trim()}");
        }
    }

    private static string FfmpegSeconds(MediaTime time) =>
        (ToMicroseconds(time) / 1_000_000m).ToString("0.000000", CultureInfo.InvariantCulture);

    private static string Stream(int index) => "0:" + index.ToString(CultureInfo.InvariantCulture);

    private static int RequireVideo(McpMediaSource source) => source.Binding.VideoStreamIndex ??
        throw new McpOperationException("video_unavailable", "The bound media has no video stream.");

    private static int RequireAudio(McpMediaSource source) => source.Binding.AudioStreamIndex ??
        throw new McpOperationException("audio_unavailable", "The bound media has no audio stream.");
}
