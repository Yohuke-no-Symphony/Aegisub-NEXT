using System.Text;
using System.Text.Json;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Workspace;
using AegiNext.Mcp.Protocol;
using AegiNext.Media.Probing;
using AegiNext.Media.Processes;

namespace AegiNext.Desktop.Automation;

internal sealed partial class McpMediaTools
{
    internal const string WHISPER_VERSION = "1.9.6";
    private const int MAX_TRANSCRIPT_FILE_BYTES = 64 * 1024 * 1024;
    private const int MAX_INLINE_TRANSCRIPT_BYTES = 128 * 1024;

    private static async Task<McpToolResult> TranscribeClipAsync(WorkbenchSession session, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var source = session.CaptureMcpMediaSource();
        RequireAudio(source);
        var range = ReadRange(arguments, source.Document, source.Duration);
        var language = ReadString(arguments, "language", "auto").ToLowerInvariant();
        if (language != "auto" && (language.Length is < 2 or > 3 || !language.All(char.IsAsciiLetterLower)))
        {
            throw InvalidArguments("language must be a Whisper language code, or auto.");
        }

        var executable = RequireWhisperExecutable();
        var store = new McpSpeechModelStore(session.PreferencesStore.DirectoryPath);
        var model = store.ReadActiveModel()
            ?? throw new McpOperationException("speech_model_invalid", "Select a Whisper model in AegiNext settings.");
        if (model.EnglishOnly && language is not ("auto" or "en"))
        {
            throw InvalidArguments("The active Whisper model supports English only.");
        }
        if (!store.IsPresent(model))
        {
            throw new McpOperationException("speech_model_missing", "Download or import the Whisper model in AegiNext settings.");
        }
        if (!await store.IsVerifiedAsync(model, cancellationToken))
        {
            throw new McpOperationException("speech_model_invalid", "The installed Whisper model failed verification. Reinstall it in AegiNext settings.");
        }

        var version = await MediaToolProcess.RunAsync(executable, ["--version"], TimeSpan.FromSeconds(10), 4096, 4096, cancellationToken);
        if (version.ExitCode != 0 || version.StandardOutput.Trim() != "whisper.cpp version: " + WHISPER_VERSION)
        {
            throw new McpOperationException("speech_runtime_unavailable", "The AegiNext Whisper executable is missing or incompatible.");
        }

        var modelDirectory = store.DirectoryPath;
        using var scratch = new McpMediaArtifactBatch(modelDirectory);
        var wav = scratch.Stage("speech.wav");
        var rawBase = scratch.Stage("raw-transcript");
        var ffmpeg = MediaToolchain.ResolveFfmpeg();
        await MediaToolchain.ValidateFfmpegAsync(ffmpeg, cancellationToken);
        await WriteWavAsync(ffmpeg, source, range, wav, true, cancellationToken);
        var result = await MediaToolProcess.RunAsync(executable,
            ["--model", model.FileName, "--file", Path.GetRelativePath(modelDirectory, wav),
                "--language", language, "--no-gpu", "--no-prints", "--output-json", "--output-file", Path.GetRelativePath(modelDirectory, rawBase)],
            mediaToolTimeout, 65536, 65536, cancellationToken, modelDirectory, captureStandardOutput: false);
        var rawPath = rawBase + ".json";
        if (result.ExitCode != 0 || !File.Exists(rawPath))
        {
            throw new McpOperationException("speech_recognition_failed", $"Whisper could not transcribe the clip. {result.StandardError.Trim()}");
        }

        var transcript = (await Task.Run(() => ReadTranscriptAsync(rawPath, range, cancellationToken), cancellationToken)) with
        {
            ModelId = model.Id,
            ModelName = model.DisplayName
        };
        using var artifacts = new McpMediaArtifactBatch(source.ArtifactRoot);
        const string TRANSCRIPT_FILE = "transcript.json";
        await using (var output = File.Open(artifacts.Stage(TRANSCRIPT_FILE), FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await JsonSerializer.SerializeAsync(output, transcript, McpJson.Options, cancellationToken);
        }

        session.VerifyMcpMediaSource(source);
        var preview = TakeInlineTranscript(transcript.Segments);
        var response = McpToolResult.From(new
        {
            transcript.ModelId,
            transcript.ModelName,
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

    internal static string? FindWhisperExecutable()
    {
        var directory = AppContext.BaseDirectory;
        var name = OperatingSystem.IsWindows() ? "whisper-cli.exe" : "whisper-cli";
        var bundled = Path.Combine(directory, "tools", name);
        if (File.Exists(bundled))
        {
            return bundled;
        }

        var configured = Environment.GetEnvironmentVariable("AEGINEXT_WHISPER_PATH");
        return !File.Exists(Path.Combine(directory, "media-runtime.json")) && configured is not null &&
            Path.IsPathFullyQualified(configured) && File.Exists(configured) ? configured : null;
    }

    private static string RequireWhisperExecutable() => FindWhisperExecutable() ??
        throw new McpOperationException("speech_runtime_unavailable", "The AegiNext Whisper executable is unavailable in this build.");
}
