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
    private bool alignmentUnavailable;
    private string? detectedLanguage;

    internal bool NeedsLanguageDetection => language == "auto" && !model.EnglishOnly;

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
        var requestedLanguage = model.EnglishOnly ? "en" : language;
        var defaultLanguage = detectedLanguage;
        if (defaultLanguage is null || !windows.Any(window => window.PreferDetectedLanguage))
        {
            return await RecognizeLanguageBatchAsync(windows, requestedLanguage, timeout, inactivityTimeout, reportProgress, token).ConfigureAwait(false);
        }
        if (windows.All(window => window.PreferDetectedLanguage))
        {
            return await RecognizeLanguageBatchAsync(windows, defaultLanguage, timeout, inactivityTimeout, reportProgress, token).ConfigureAwait(false);
        }

        var recognized = new IReadOnlyList<SpeakerRecognizedSegment>[windows.Count];
        var completed = 0;
        foreach (var group in windows.Select((window, index) => (Window: window, Index: index)).GroupBy(item => item.Window.PreferDetectedLanguage))
        {
            var batch = group.ToArray();
            var offset = completed;
            var output = await RecognizeLanguageBatchAsync(batch.Select(item => item.Window).ToArray(), group.Key ? defaultLanguage : requestedLanguage,
                timeout, inactivityTimeout, value => reportProgress(offset + value), token).ConfigureAwait(false);
            for (var index = 0; index < batch.Length; index++)
            {
                recognized[batch[index].Index] = output[index];
            }
            completed += batch.Length;
        }
        return recognized;
    }

    private async Task<IReadOnlyList<SpeakerRecognizedSegment>[]> RecognizeLanguageBatchAsync(IReadOnlyList<SpeakerRecognitionInput> windows,
        string requestedLanguage, TimeSpan timeout, TimeSpan inactivityTimeout, Action<double> reportProgress, CancellationToken token)
    {
        await VerifyAsync(token).ConfigureAwait(false);
        using var scratch = new McpMediaArtifactBatch(store.DirectoryPath);
        var arguments = new List<string> { "--model", model.FileName, "--language", requestedLanguage, "--max-context", "0" };
        var outputs = new string[windows.Count];
        for (var index = 0; index < windows.Count; index++)
        {
            var inputPath = await PrepareInputPathAsync(windows[index].AudioPath, scratch.Stage($"audio-{index}.wav"), token).ConfigureAwait(false);
            arguments.Add("--file");
            arguments.Add(inputPath);
            outputs[index] = scratch.Stage($"transcript-{index}");
        }

        McpWhisperBatchExecution? execution = null;
        var runtime = transcriber ??= McpWhisperRuntime.CreateTranscriber();
        if (!alignmentUnavailable && AlignmentPreset(model) is { } preset)
        {
            try
            {
                execution = await runtime.TranscribeBatchAsync(mode, [.. arguments, "--no-flash-attn", "--dtw", preset],
                    store.DirectoryPath, outputs.Select(output => output + "-aligned").ToArray(), timeout, inactivityTimeout,
                    reportProgress, token, detailedOutput: true).ConfigureAwait(false);
            }
            catch (McpOperationException error) when (error.Code is "speech_recognition_failed" or "speech_gpu_unavailable")
            {
                alignmentUnavailable = true;
                System.Diagnostics.Trace.TraceWarning("Whisper token alignment is unavailable: {0}", error.Message);
            }
        }

        execution ??= await runtime.TranscribeBatchAsync(mode, arguments, store.DirectoryPath, outputs, timeout,
            inactivityTimeout, reportProgress, token, detailedOutput: true).ConfigureAwait(false);
        var recognized = new IReadOnlyList<SpeakerRecognizedSegment>[windows.Count];
        for (var index = 0; index < windows.Count; index++)
        {
            recognized[index] = await SpeakerWhisperTranscriptReader.ReadAsync(execution.TranscriptPaths[index], windows[index].Range, token).ConfigureAwait(false);
        }

        return recognized;
    }

    internal async Task PrimeLanguageAsync(IReadOnlyList<SpeakerRecognitionInput> windows, CancellationToken token)
    {
        await VerifyAsync(token).ConfigureAwait(false);
        using var scratch = new McpMediaArtifactBatch(store.DirectoryPath);
        var arguments = new List<string> { "--model", model.FileName, "--language", "auto", "--detect-language" };
        var outputs = new string[windows.Count];
        for (var index = 0; index < windows.Count; index++)
        {
            arguments.Add("--file");
            arguments.Add(await PrepareInputPathAsync(windows[index].AudioPath, scratch.Stage($"audio-{index}.wav"), token).ConfigureAwait(false));
            outputs[index] = scratch.Stage($"language-{index}");
        }

        try
        {
            var execution = await (transcriber ??= McpWhisperRuntime.CreateTranscriber()).TranscribeBatchAsync(mode, arguments,
                store.DirectoryPath, outputs, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(2), _ => { }, token).ConfigureAwait(false);
            var candidates = new List<string>();
            for (var index = 0; index < windows.Count; index++)
            {
                var detected = await McpMediaTools.ReadTranscriptAsync(execution.TranscriptPaths[index], windows[index].Range, token).ConfigureAwait(false);
                candidates.Add(detected.Language);
            }

            var consensus = candidates.Distinct(StringComparer.Ordinal).ToArray();
            if (consensus is [{ Length: 2 or 3 } selected] && selected.All(char.IsAsciiLetterLower))
            {
                detectedLanguage = selected;
            }
        }
        catch (McpOperationException error) when (error.Code is "speech_recognition_failed" or "speech_result_invalid")
        {
            System.Diagnostics.Trace.TraceWarning("Whisper could not select a language for the analysis: {0}", error.Message);
        }
    }

    internal static string? AlignmentPreset(McpSpeechModel model)
    {
        if (model.IsLocal)
        {
            return null;
        }

        var quantization = model.Id.IndexOf("-q", StringComparison.Ordinal);
        var family = quantization < 0 ? model.Id : model.Id[..quantization];
        return family switch
        {
            "tiny" or "tiny.en" or "base" or "base.en" or "small" or "small.en" or "medium" or "medium.en" => family,
            "large-v1" or "large-v2" or "large-v3" or "large-v3-turbo" => family.Replace('-', '.'),
            _ => null
        };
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
