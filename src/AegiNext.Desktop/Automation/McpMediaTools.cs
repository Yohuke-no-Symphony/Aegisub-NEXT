using System.Text.Json;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Workspace;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Automation;

internal sealed partial class McpMediaTools
{
    internal static IReadOnlyList<McpToolDefinition> Definitions { get; } =
    [
        .. CreateSpeakerDefinitions(),
        new("extract_media", "Extract a subtitle or a project-time range, optionally with context. Returns local paths by default. " +
            "To listen directly, use format wav and delivery inline. Poll get_job for the WAV audio block (16 kHz mono PCM, " +
            "up to 30 seconds including context). targetStartTimeUs and targetEndTimeUs identify the requested interval within the excerpt.",
            McpJson.Schema("""
                {
                  "type":"object",
                  "properties":{
                    "subtitleId":{"type":"string","format":"uuid"},
                    "startTimeUs":{"type":"integer","minimum":0},
                    "endTimeUs":{"type":"integer","minimum":1},
                    "format":{"type":"string","enum":["wav","mp4","both"]},
                    "delivery":{"type":"string","enum":["path","inline"],"default":"path","description":"Inline delivery is available for wav only."},
                    "paddingBeforeUs":{"type":"integer","minimum":0,"default":0,"description":"Extra context before the target, clipped at media start."},
                    "paddingAfterUs":{"type":"integer","minimum":0,"default":0,"description":"Extra context after the target, clipped at media end."}
                  },
                  "required":["format"]
                }
                """), true, LongRunning: true),
        new("capture_frames", "Capture PNG frames without moving playback. Supply timeUs, timesUs, a subtitleId, or a project-time range. The range returns evenly spaced samples.",
            McpJson.Schema("""
                {"type":"object","properties":{"timeUs":{"type":"integer","minimum":0},"timesUs":{"type":"array","items":{"type":"integer","minimum":0},"minItems":1,"maxItems":6},"subtitleId":{"type":"string","format":"uuid"},"startTimeUs":{"type":"integer","minimum":0},"endTimeUs":{"type":"integer","minimum":1},"sampleCount":{"type":"integer","minimum":1,"maximum":6,"default":3},"includeSubtitles":{"type":"boolean","default":false}}}
                """), true, LongRunning: true),
        new("transcribe_clip", "Transcribe with local Whisper. Select a subtitleId, project-time range, or resultId + turnId + source from get_speaker_result. Choose target only when hasTargetAudio is true. An explicit end beyond mediaDurationUs is clamped. Returns actual times, rangeClamped, segment review signals and transcriptPath with full tokens.",
            McpJson.Schema("""
                {
                  "type":"object",
                  "properties":{
                    "subtitleId":{"type":"string","format":"uuid"},
                    "startTimeUs":{"type":"integer","minimum":0},
                    "endTimeUs":{"type":"integer","minimum":1},
                    "resultId":{"type":"string","format":"uuid"},
                    "turnId":{"type":"string","format":"uuid"},
                    "source":{"type":"string","enum":["original","target"]},
                    "includeTokens":{"type":"boolean","default":false,"description":"Include Whisper text tokens with available project times and probabilities in the inline preview."},
                    "language":{"type":"string","description":"Whisper language code such as zh, ja, or en, or auto to detect","default":"auto"}
                  }
                }
                """), true, LongRunning: true),
        new("run_timing_analysis", "Analyze the project's bound audio with the configured Koumori ONNX model. Returns an analysis ID without editing subtitles.",
            McpJson.Schema("""{"type":"object","properties":{}}"""), true, LongRunning: true),
        new("get_timing_result", "Read a page of segments or boundary candidates from the latest completed Koumori analysis. Times are in project microseconds.",
            McpJson.Schema("""
                {"type":"object","properties":{"resultId":{"type":"string","format":"uuid"},"kind":{"type":"string","enum":["segments","boundaries"],"default":"segments"},"offset":{"type":"integer","minimum":0,"default":0},"limit":{"type":"integer","minimum":1,"maximum":500,"default":100}}}
                """), true),
        new("apply_timing_result", "Create subtitle tracks from a completed Koumori analysis in one undo step. Optionally select segment indexes or supply adjusted intervals.",
            McpJson.Schema("""
                {"type":"object","properties":{"resultId":{"type":"string","format":"uuid"},"segmentIndexes":{"type":"array","items":{"type":"integer","minimum":0},"minItems":1,"uniqueItems":true},"intervals":{"type":"array","items":{"type":"object","properties":{"startTimeUs":{"type":"integer","minimum":0},"endTimeUs":{"type":"integer","minimum":1}},"required":["startTimeUs","endTimeUs"],"additionalProperties":false},"minItems":1}},"required":["resultId"]}
                """), false)
    ];

    internal Task<McpToolResult> ExecuteAsync(WorkbenchSession session, string name, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return name switch
        {
            "run_speaker_analysis" => RunSpeakerAnalysisAsync(session, arguments, cancellationToken),
            "get_speaker_result" => Task.FromResult(GetSpeakerResult(session, arguments)),
            "get_speaker_evidence" => Task.FromResult(GetSpeakerEvidence(session, arguments)),
            "get_speaker_audio" => GetSpeakerAudioAsync(session, arguments, cancellationToken),
            "register_speaker_sample" => RegisterSpeakerSampleAsync(session, arguments, cancellationToken),
            "review_speaker_turn" => Task.FromResult(ReviewSpeakerTurn(session, arguments)),
            "review_speaker_group" => Task.FromResult(ReviewSpeakerGroup(session, arguments)),
            "apply_speaker_result" => ApplySpeakerResultAsync(session, arguments, cancellationToken),
            "extract_media" => ExtractMediaAsync(session, arguments, cancellationToken),
            "capture_frames" => CaptureFramesAsync(session, arguments, cancellationToken),
            "transcribe_clip" => TranscribeClipAsync(session, arguments, cancellationToken),
            "run_timing_analysis" => RunTimingAnalysisAsync(session, cancellationToken),
            "get_timing_result" => Task.FromResult(GetTimingResult(session, arguments)),
            "apply_timing_result" => Task.FromResult(ApplyTimingResult(session, arguments, cancellationToken)),
            _ => throw new McpOperationException("unknown_tool", $"Unknown media tool: {name}.")
        };
    }

    private static long ToMicroseconds(MediaTime time) => McpProjectTimeConverter.ToMicroseconds(time);

    private static MediaTime ReadTime(JsonElement value, string name)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var ticks) || ticks < 0)
        {
            throw InvalidArguments($"{name} must be a nonnegative integer in microseconds.");
        }

        return new(ticks, McpProjectTimeConverter.Microseconds.Denominator);
    }

    private static Guid ReadId(JsonElement value, string name, bool allowEmpty = false)
    {
        if (value.ValueKind != JsonValueKind.String || !value.TryGetGuid(out var id) || (!allowEmpty && id == Guid.Empty))
        {
            throw InvalidArguments(allowEmpty ? $"{name} must be a UUID." : $"{name} must be a nonempty UUID.");
        }

        return id;
    }

    private static string ReadString(JsonElement arguments, string name, string? fallback = null)
    {
        if (!arguments.TryGetProperty(name, out var value) && fallback is not null)
        {
            return fallback;
        }
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
        {
            throw InvalidArguments($"{name} must be a nonempty string.");
        }

        return value.GetString()!;
    }

    private static bool ReadFlag(JsonElement args, string name, bool fallback) =>
        !args.TryGetProperty(name, out var value) ? fallback : value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean() : throw InvalidArguments(name + " must be boolean.");

    private static int ReadInt(JsonElement arguments, string name, int fallback, int minimum, int maximum)
    {
        if (!arguments.TryGetProperty(name, out var value))
        {
            return fallback;
        }
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number) || number < minimum || number > maximum)
        {
            throw InvalidArguments($"{name} must be between {minimum} and {maximum}.");
        }

        return number;
    }

    private static MediaTimeRange ReadRange(JsonElement arguments, ProjectDocument document, MediaTime duration)
    {
        var hasSubtitle = arguments.TryGetProperty("subtitleId", out var subtitleId);
        var hasStart = arguments.TryGetProperty("startTimeUs", out _);
        var hasEnd = arguments.TryGetProperty("endTimeUs", out _);
        if (hasSubtitle)
        {
            if (hasStart || hasEnd)
            {
                throw InvalidArguments("Choose subtitleId or a time range.");
            }

            var id = ReadId(subtitleId, "subtitleId");
            var subtitle = document.Subtitles.FirstOrDefault(line => line.Id == id)
                ?? throw new McpOperationException("subtitle_not_found", "The subtitle is not present in this project.");
            return CreateRange(subtitle.Start, subtitle.End, duration);
        }

        return ReadExplicitRange(arguments, duration);
    }

    private static MediaTimeRange ReadExplicitRange(JsonElement arguments, MediaTime duration)
    {
        var (start, end) = ReadEndpoints(arguments);
        return CreateRange(start, end, duration);
    }

    private static MediaTimeRange ReadTranscriptionRange(JsonElement arguments, ProjectDocument document, MediaTime duration,
        out bool rangeClamped)
    {
        rangeClamped = false;
        if (arguments.TryGetProperty("subtitleId", out _))
        {
            return ReadRange(arguments, document, duration);
        }

        var (start, end) = ReadEndpoints(arguments);
        if (end > duration)
        {
            end = new(McpProjectTimeConverter.MediaDurationUs(duration), McpProjectTimeConverter.Microseconds.Denominator);
            rangeClamped = true;
        }
        return CreateRange(start, end, duration);
    }

    private static (MediaTime Start, MediaTime End) ReadEndpoints(JsonElement arguments)
    {
        if (!arguments.TryGetProperty("startTimeUs", out var start) || !arguments.TryGetProperty("endTimeUs", out var end))
        {
            throw InvalidArguments("Supply both startTimeUs and endTimeUs for a time range.");
        }

        return (ReadTime(start, "startTimeUs"), ReadTime(end, "endTimeUs"));
    }

    private static MediaTimeRange CreateRange(MediaTime start, MediaTime end, MediaTime duration)
    {
        if (start < MediaTime.Zero || end <= start || end > duration)
        {
            throw InvalidArguments("The time range must be nonempty and inside the bound media.");
        }

        return new(start, end);
    }

    private static McpOperationException InvalidArguments(string message) => new("invalid_arguments", message);
}
