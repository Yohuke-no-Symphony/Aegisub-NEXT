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

    internal static Func<string, MediaTimeRange, CancellationToken, Task<IReadOnlyList<SpeakerRecognizedSegment>>> Create(
        string preferencesDirectory, string language) => new SpeakerWhisperTranscription(preferencesDirectory, language).RecognizeAsync;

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
        var inputPath = wav;
        var relative = Path.GetRelativePath(store.DirectoryPath, wav);
        if (Path.IsPathRooted(relative) || !relative.All(char.IsAscii))
        {
            inputPath = scratch.Stage("audio.wav");
            await using var source = File.OpenRead(wav);
            await using var copy = File.Create(inputPath);
            await source.CopyToAsync(copy, token).ConfigureAwait(false);
        }
        var execution = await McpWhisperRuntime.CreateTranscriber().TranscribeAsync(mode,
            ["--model", model.FileName, "--file", Path.GetRelativePath(store.DirectoryPath, inputPath), "--language", language],
            store.DirectoryPath, scratch.Stage("transcript"), TimeSpan.FromHours(24), token).ConfigureAwait(false);
        return (await McpMediaTools.ReadTranscriptAsync(execution.TranscriptPath, range, token).ConfigureAwait(false)) with
        {
            ModelId = model.Id,
            ModelName = model.DisplayName,
            ComputeBackend = execution.ComputeBackend,
            ComputeFallbackReason = execution.ComputeFallbackReason
        };
    }

    private async Task<IReadOnlyList<SpeakerRecognizedSegment>> RecognizeAsync(string wav, MediaTimeRange range, CancellationToken token)
    {
        var result = await ReadAsync(wav, range, token).ConfigureAwait(false);
        return result.Segments.Select(value => new SpeakerRecognizedSegment(value.StartTimeUs, value.EndTimeUs, value.Text)).ToArray();
    }
}
