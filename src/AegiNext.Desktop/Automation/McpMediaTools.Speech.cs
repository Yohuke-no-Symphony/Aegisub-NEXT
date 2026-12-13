using System.Text;
using System.Text.Json;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Speech;
using AegiNext.Desktop.Workspace;
using AegiNext.Mcp.Protocol;
using AegiNext.Media.Probing;

namespace AegiNext.Desktop.Automation;

internal sealed partial class McpMediaTools
{
    private const int MAX_TRANSCRIPT_FILE_BYTES = 64 * 1024 * 1024;
    private const int MAX_INLINE_TRANSCRIPT_BYTES = 128 * 1024;

    private static async Task<McpToolResult> TranscribeClipAsync(WorkbenchSession session, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var source = session.CaptureMcpMediaSource();
        RequireAudio(source);
        var byTurn = arguments.TryGetProperty("resultId", out _) || arguments.TryGetProperty("turnId", out _) ||
            arguments.TryGetProperty("source", out _);
        var request = byTurn ? ReadSpeakerAudioRequest(session, arguments) : null;
        var range = request is null ? ReadRange(arguments, source.Document, source.Duration)
            : new MediaTimeRange(request.Turn.Start, request.Turn.End);
        var language = ReadString(arguments, "language", "auto").ToLowerInvariant();
        var recognizer = new SpeakerWhisperTranscription(session.PreferencesStore.DirectoryPath, language);
        await recognizer.VerifyAsync(cancellationToken);
        using var scratch = new McpMediaArtifactBatch(source.ArtifactRoot);
        var wav = scratch.Stage("speech.wav");
        if (request is null)
        {
            var ffmpeg = MediaToolchain.ResolveFfmpeg();
            await MediaToolchain.ValidateFfmpegAsync(ffmpeg, cancellationToken);
            await WriteWavAsync(ffmpeg, source, range, wav, true, cancellationToken);
        }
        else
        {
            await request.WriteAsync(session, wav, cancellationToken);
        }
        var transcript = (await recognizer.ReadAsync(wav, range, cancellationToken)) with
        {
            ResultId = request?.ResultId,
            TurnId = request?.Turn.Id,
            SpeakerId = request?.Turn.SpeakerId,
            Source = request?.Source
        };
        using var artifacts = new McpMediaArtifactBatch(source.ArtifactRoot);
        const string TRANSCRIPT_FILE = "transcript.json";
        await using (var output = File.Open(artifacts.Stage(TRANSCRIPT_FILE), FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await JsonSerializer.SerializeAsync(output, transcript, McpJson.Options, cancellationToken);
        }

        session.VerifyMcpMediaSource(source);
        request?.VerifyCurrent(session);
        var preview = TakeInlineTranscript(transcript.Segments);
        var response = McpToolResult.From(new
        {
            transcript.ResultId,
            transcript.TurnId,
            transcript.SpeakerId,
            transcript.Source,
            transcript.ModelId,
            transcript.ModelName,
            transcript.ComputeBackend,
            transcript.ComputeFallbackReason,
            transcript.Language,
            transcript.StartTimeUs,
            transcript.EndTimeUs,
            SegmentCount = transcript.Segments.Count,
            Segments = preview,
            TranscriptPath = artifacts.GetPublishedPath(TRANSCRIPT_FILE)
        });
        artifacts.Publish(cancellationToken);
        return response;
    }

    internal static async Task<McpSpeechTranscript> ReadTranscriptAsync(string path, MediaTimeRange range,
        CancellationToken cancellationToken)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous);
        if (input.Length > MAX_TRANSCRIPT_FILE_BYTES)
        {
            throw new McpOperationException("speech_result_too_large", "The transcription exceeds the supported result size. Request a shorter range.");
        }

        using var parsed = await JsonDocument.ParseAsync(input, cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = parsed.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("transcription", out var segments) ||
            segments.ValueKind != JsonValueKind.Array || !root.TryGetProperty("result", out var result) ||
            result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("language", out var language) ||
            language.ValueKind != JsonValueKind.String)
        {
            throw InvalidTranscript();
        }

        var startTime = ToMicroseconds(range.Start);
        var endTime = ToMicroseconds(range.End);
        var duration = endTime - startTime;
        var entries = new List<McpSpeechSegment>();
        foreach (var segment in segments.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (segment.ValueKind != JsonValueKind.Object || !segment.TryGetProperty("offsets", out var offsets) ||
                offsets.ValueKind != JsonValueKind.Object || !segment.TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String)
            {
                throw InvalidTranscript();
            }

            var from = ReadWhisperOffset(offsets, "from", duration);
            var to = ReadWhisperOffset(offsets, "to", duration);
            var line = text.GetString()!.Trim();
            if (from < to && line.Length != 0)
            {
                entries.Add(new(startTime + from, startTime + to, line));
            }
        }

        return new(language.GetString()!, startTime, endTime, entries);
    }

    private static long ReadWhisperOffset(JsonElement offsets, string name, long durationUs)
    {
        if (!offsets.TryGetProperty(name, out var offset) || offset.ValueKind != JsonValueKind.Number || !offset.TryGetInt64(out var milliseconds))
        {
            throw InvalidTranscript();
        }

        var limited = Math.Clamp(milliseconds, 0, durationUs / 1000 + 1);
        return (long)Math.Min(limited * 1000m, durationUs);
    }

    private static McpOperationException InvalidTranscript() => new("speech_result_invalid", "Whisper returned an invalid transcription.");

    private static List<McpSpeechSegment> TakeInlineTranscript(IReadOnlyList<McpSpeechSegment> segments)
    {
        var remaining = MAX_INLINE_TRANSCRIPT_BYTES;
        var preview = new List<McpSpeechSegment>();
        foreach (var segment in segments)
        {
            remaining -= Encoding.UTF8.GetByteCount(segment.Text) * 3 + 128;
            if (remaining < 0)
            {
                break;
            }

            preview.Add(segment);
        }

        return preview;
    }

}
