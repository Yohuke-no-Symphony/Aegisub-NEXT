using System.Text.Json;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Speech;
using AegiNext.Desktop.Workspace;
using AegiNext.Mcp.Protocol;
using AegiNext.Media.Probing;

namespace AegiNext.Desktop.Automation;

internal sealed partial class McpMediaTools
{
    private static async Task<McpToolResult> TranscribeClipAsync(WorkbenchSession session, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var source = session.CaptureMcpMediaSource();
        RequireAudio(source);
        var byTurn = arguments.TryGetProperty("resultId", out _) || arguments.TryGetProperty("turnId", out _) ||
            arguments.TryGetProperty("source", out _);
        var request = byTurn ? ReadSpeakerAudioRequest(session, arguments) : null;
        var rangeClamped = false;
        var range = request is null ? ReadTranscriptionRange(arguments, source.Document, source.Duration, out rangeClamped)
            : new MediaTimeRange(request.Turn.Start, request.Turn.End);
        var language = ReadString(arguments, "language", "auto").ToLowerInvariant();
        var includeTokens = ReadFlag(arguments, "includeTokens", false);
        using var recognizer = new SpeakerWhisperTranscription(session.PreferencesStore.DirectoryPath, language);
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
            RangeClamped = rangeClamped,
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
        var response = McpToolResult.From(new
        {
            transcript.ResultId,
            transcript.TurnId,
            transcript.SpeakerId,
            transcript.Source,
            transcript.ModelId,
            transcript.ModelName,
            transcript.ComputeBackend,
            transcript.EncoderExecution,
            transcript.ComputeFallbackReason,
            transcript.Language,
            transcript.StartTimeUs,
            transcript.EndTimeUs,
            transcript.RangeClamped,
            SegmentCount = transcript.Segments.Count,
            Segments = transcript.TakeInlineSegments(includeTokens),
            TranscriptPath = artifacts.GetPublishedPath(TRANSCRIPT_FILE)
        });
        artifacts.Publish(cancellationToken);
        return response;
    }
}
