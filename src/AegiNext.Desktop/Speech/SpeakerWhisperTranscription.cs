using AegiNext.Core.Timing;
using AegiNext.Desktop.Automation;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerWhisperTranscription
{
    private readonly McpSpeechModelStore store;
    private readonly McpSpeechModel model;
    private readonly McpSpeechComputeMode mode;
    private readonly string language;
    private McpWhisperTranscriber? transcriber;
    private bool verified;

    internal SpeakerWhisperTranscription(string preferencesDirectory, string language)
    {
        this.language = language.ToLowerInvariant();
        if (this.language != "auto" && (this.language.Length is < 2 or > 3 || !this.language.All(char.IsAsciiLetterLower)))
        {
            throw new McpOperationException("invalid_arguments", "language must be a Whisper language code, or auto.");
        }
        store = new(preferencesDirectory);
        mode = store.ReadComputeMode();
        model = store.ReadActiveModel() ??
            throw new McpOperationException("speech_model_invalid", "Select a Whisper model in AegiNext settings.");
        if (model.EnglishOnly && this.language is not ("auto" or "en"))
        {
            throw new McpOperationException("invalid_arguments", "The active Whisper model supports English only.");
        }
        if (!store.IsPresent(model))
        {
            throw new McpOperationException("speech_model_missing", "Download or import the Whisper model in AegiNext settings.");
        }
    }

    internal async Task VerifyAsync(CancellationToken token)
    {
        if (!verified && !await store.IsVerifiedAsync(model, token).ConfigureAwait(false))
        {
            throw new McpOperationException("speech_model_invalid", "The installed Whisper model failed verification. Reinstall it in AegiNext settings.");
        }
        verified = true;
    }

    internal async Task<McpSpeechTranscript> ReadAsync(string wav, MediaTimeRange range, CancellationToken token)
    {
        await VerifyAsync(token).ConfigureAwait(false);
        using var scratch = new McpMediaArtifactBatch(store.DirectoryPath);
        var inputPath = await PrepareInputPathAsync(wav, scratch.Stage("audio.wav"), token).ConfigureAwait(false);
        var execution = await (transcriber ??= McpWhisperRuntime.CreateTranscriber()).TranscribeAsync(mode,
            ["--model", model.FileName, "--file", inputPath, "--language", language],
            store.DirectoryPath, scratch.Stage("transcript"), TimeSpan.FromHours(24), token).ConfigureAwait(false);
        return (await McpMediaTools.ReadTranscriptAsync(execution.TranscriptPath, range, token).ConfigureAwait(false)) with
        {
            ModelId = model.Id,
            ModelName = model.DisplayName,
            ComputeBackend = execution.ComputeBackend,
            ComputeFallbackReason = execution.ComputeFallbackReason
        };
    }

    internal async Task<IReadOnlyList<SpeakerRecognizedSegment>[]> RecognizeBatchAsync(
        IReadOnlyList<SpeakerRecognitionInput> windows, TimeSpan timeout, TimeSpan inactivityTimeout,
        Action<double> reportProgress, CancellationToken token)
    {
        await VerifyAsync(token).ConfigureAwait(false);
        using var scratch = new McpMediaArtifactBatch(store.DirectoryPath);
        var arguments = new List<string> { "--model", model.FileName, "--language", language };
        var outputs = new string[windows.Count];
        for (var index = 0; index < windows.Count; index++)
        {
            var inputPath = await PrepareInputPathAsync(windows[index].AudioPath, scratch.Stage($"audio-{index}.wav"), token).ConfigureAwait(false);
            arguments.Add("--file");
            arguments.Add(inputPath);
            outputs[index] = scratch.Stage($"transcript-{index}");
        }

        var execution = await (transcriber ??= McpWhisperRuntime.CreateTranscriber()).TranscribeBatchAsync(mode,
            arguments, store.DirectoryPath, outputs, timeout, inactivityTimeout, reportProgress, token).ConfigureAwait(false);
        var recognized = new IReadOnlyList<SpeakerRecognizedSegment>[windows.Count];
        for (var index = 0; index < windows.Count; index++)
        {
            var transcript = await McpMediaTools.ReadTranscriptAsync(execution.TranscriptPaths[index], windows[index].Range, token).ConfigureAwait(false);
            recognized[index] = transcript.Segments.Select(value => new SpeakerRecognizedSegment(value.StartTimeUs, value.EndTimeUs, value.Text)).ToArray();
        }

        return recognized;
    }

    private async Task<string> PrepareInputPathAsync(string wav, string stagedPath, CancellationToken token)
    {
        var relative = Path.GetRelativePath(store.DirectoryPath, wav);
        if (!Path.IsPathRooted(relative) && relative.All(char.IsAscii))
        {
            return relative;
        }

        await using var source = File.OpenRead(wav);
        await using var copy = File.Create(stagedPath);
        await source.CopyToAsync(copy, token).ConfigureAwait(false);
        return Path.GetRelativePath(store.DirectoryPath, stagedPath);
    }
}
