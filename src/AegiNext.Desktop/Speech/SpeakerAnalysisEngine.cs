using System.Diagnostics;
using System.Text.Json;
using AegiNext.Application.Tasks;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using AegiNext.Koumori;
using AegiNext.Media.Probing;
using AegiNext.Media.Processes;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerAnalysisEngine
{
    private const string DECODE = "SpeechAnalysis.ProgressDecode";
    private const string LOAD_MODELS = "SpeechAnalysis.ProgressLoadModels";
    private const string TRANSCRIBE = "SpeechAnalysis.ProgressTranscribe";
    private const string TIMING = "SpeechAnalysis.ProgressTiming";
    private const string FINALIZE = "SpeechAnalysis.ProgressFinalize";
    private static readonly TimeSpan timeout = TimeSpan.FromHours(24);
    private static readonly TimeSpan inactivityTimeout = TimeSpan.FromMinutes(5);

    internal static async Task<SpeakerAnalysisResult> AnalyzeAsync(SpeakerAnalysisRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var resultId = Guid.NewGuid();
        var directory = Path.GetFullPath(Path.Combine(request.ScratchDirectory, "speaker-" + resultId.ToString("N")));
        Directory.CreateDirectory(directory);
        var stage = DECODE;
        var succeeded = false;
        void Report(AegiTaskProgress progress)
        {
            Volatile.Write(ref stage, progress.Stage ?? DECODE);
            request.ReportProgress(progress);
        }

        try
        {
            var duration = Microseconds(request.Range.Duration);
            Report(new(DECODE, 0, duration));
            var sourcePath = Path.Combine(directory, SpeakerInferenceWorker.INPUT);
            var ffmpeg = MediaToolchain.ResolveFfmpeg();
            await MediaToolchain.ValidateFfmpegAsync(ffmpeg, cancellationToken).ConfigureAwait(false);
            await McpMediaTools.WriteWavAsync(ffmpeg, request.MediaPath, request.AudioStreamIndex, request.MediaOrigin + request.Range.Start,
                request.Range.Duration, sourcePath, forRecognition: true, cancellationToken,
                completed => Report(new(DECODE, Math.Clamp(completed, 0, duration), duration))).ConfigureAwait(false);

            var input = Path.Combine(directory, "request.json");
            await File.WriteAllBytesAsync(input, JsonSerializer.SerializeToUtf8Bytes(new SpeakerInferenceRequest(request.Models, request.References,
                request.TargetRoleIds)), cancellationToken)
                .ConfigureAwait(false);
            Report(new(LOAD_MODELS));
            SpeakerInferenceProgress? lastProgress = null;
            bool ObserveWorker(string line)
            {
                if (!SpeakerInferenceProgress.TryParse(line, out var progress) ||
                    (lastProgress is { } previous && previous.Stage == progress.Stage && previous.Total == progress.Total &&
                     previous.Completed >= progress.Completed))
                {
                    return false;
                }

                lastProgress = progress;
                Report(progress.Total > 0 ? new(progress.Stage, progress.Completed, progress.Total) : new(progress.Stage));
                return true;
            }

            var executable = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "aegi-next.exe" : "aegi-next");
            var worker = await MediaToolProcess.RunAsync(executable, ["--speaker-analysis-worker", input], timeout, 65536, 262144,
                cancellationToken, directory, captureStandardOutput: false,
                monitor: new(inactivityTimeout, OnStandardOutputLine: ObserveWorker)).ConfigureAwait(false);
            if (worker.ExitCode != 0)
            {
                throw new InvalidOperationException($"Speaker analysis failed ({worker.ExitCode}). {worker.StandardError.Trim()}");
            }
            var outputPath = Path.Combine(directory, SpeakerInferenceWorker.OUTPUT);
            SpeakerInferenceOutput output;
            await using (var report = File.OpenRead(outputPath))
            {
                output = await JsonSerializer.DeserializeAsync<SpeakerInferenceOutput>(report, cancellationToken: cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidDataException("Missing speaker analysis result.");
            }
            File.Delete(input);
            File.Delete(outputPath);
            var original = new SpeakerWaveFile(sourcePath);
            var originUs = Microseconds(request.Range.Start);
            var results = await CompleteWindowsAsync(request, output.Turns, original, directory, originUs, Report, cancellationToken)
                .ConfigureAwait(false);
            Report(new(FINALIZE));
            foreach (var stem in output.Turns.Select(turn => turn.StemFile).OfType<string>())
            {
                File.Delete(Path.Combine(directory, stem));
            }
            cancellationToken.ThrowIfCancellationRequested();
            var ordered = results.OrderBy(value => value.StartTimeUs).ThenBy(value => value.EndTimeUs).ThenBy(value => value.SpeakerId, StringComparer.Ordinal)
                .Select((value, index) => value with { Index = index }).ToArray();
            var result = new SpeakerAnalysisResult(resultId, originUs, Microseconds(request.Range.End), directory, output.Speakers, ordered);
            succeeded = true;
            return result;
        }
        catch (TimeoutException failure)
        {
            throw new TimeoutException(Localization.Format("SpeechAnalysis.Stalled", Localization.Get(Volatile.Read(ref stage))), failure);
        }
        finally
        {
            if (!succeeded)
            {
                try
                {
                    Directory.Delete(directory, recursive: true);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    Trace.TraceWarning("Could not clean up speaker analysis files: {0}", error.Message);
                }
            }
        }
    }

    private static async Task<List<SpeakerAnalysisTurn>> CompleteWindowsAsync(SpeakerAnalysisRequest request,
        IReadOnlyList<SpeakerInferenceTurn> turns, SpeakerWaveFile original, string directory, long originUs,
        Action<AegiTaskProgress> report, CancellationToken token)
    {
        var windows = turns.GroupBy(turn => turn.Speaker)
            .SelectMany(group => SpeakerRecognitionWindow.Group(group.OrderBy(turn => turn.StartSample))).ToArray();
        var results = new List<SpeakerAnalysisTurn>();
        var transcriber = request.Transcriber;
        var timingUnavailable = false;
        KoumoriAnalyzer? timing = null;
        if (transcriber is not null && request.KoumoriModelDirectory is { Length: > 0 } modelDirectory)
        {
            report(new(LOAD_MODELS));
            try
            {
                timing = await KoumoriAnalyzer.LoadAsync(modelDirectory, token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or Microsoft.ML.OnnxRuntime.OnnxRuntimeException)
            {
                timingUnavailable = true;
            }
        }

        using (timing)
        {
            var recognizable = windows.Count(window => SpeakerRecognitionWindow.HasAudio(window[0]));
            var transcribed = 0;
            var processed = 0;
            foreach (var batch in windows.Chunk(McpWhisperTranscriber.MAXIMUM_BATCH_SIZE))
            {
                token.ThrowIfCancellationRequested();
                var prepared = new SpeakerRecognitionInput?[batch.Length];
                for (var index = 0; index < batch.Length; index++)
                {
                    prepared[index] = SpeakerRecognitionWindow.Prepare(batch[index], original, directory, originUs, processed + index, token);
                }

                IReadOnlyList<SpeakerRecognizedSegment>[]? transcripts = null;
                var inputs = prepared.OfType<SpeakerRecognitionInput>().ToArray();
                if (transcriber is not null && inputs.Length > 0)
                {
                    var completed = transcribed;
                    report(new(TRANSCRIBE, completed, recognizable));
                    transcripts = await transcriber.RecognizeBatchAsync(inputs, timeout, inactivityTimeout,
                        value => report(new(TRANSCRIBE, completed + value, recognizable)), token).ConfigureAwait(false);
                    transcribed += inputs.Length;
                    report(new(TRANSCRIBE, transcribed, recognizable));
                }

                var transcriptIndex = 0;
                var completionStage = timing is null ? FINALIZE : TIMING;
                report(new(completionStage, processed, windows.Length));
                for (var index = 0; index < batch.Length; index++)
                {
                    var input = prepared[index];
                    var transcript = transcripts is not null && input is not null ? transcripts[transcriptIndex++] : null;
                    await SpeakerRecognitionWindow.AppendAsync(results, batch[index], input, transcript, directory, originUs,
                        timing, timingUnavailable, token, request.MaximumSnapMilliseconds).ConfigureAwait(false);
                    if (input is not null)
                    {
                        File.Delete(input.AudioPath);
                    }

                    report(new(completionStage, ++processed, windows.Length));
                }
            }
        }

        return results;
    }

    internal static long ToSample(long microseconds) =>
        new MediaTime(microseconds, 1_000_000).ToTimestamp(new(1, SpeakerWaveFile.SAMPLE_RATE), MediaTimeRounding.TO_EVEN).Value;

    private static long Microseconds(MediaTime time) => time.ToTimestamp(new(1, 1_000_000), MediaTimeRounding.TO_EVEN).Value;
}
