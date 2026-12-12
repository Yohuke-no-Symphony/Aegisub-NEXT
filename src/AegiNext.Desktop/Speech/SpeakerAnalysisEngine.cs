using System.Diagnostics;
using System.Text.Json;
using AegiNext.Application.Tasks;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using AegiNext.Media.Probing;
using AegiNext.Media.Processes;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerAnalysisEngine
{
    private const string DECODE = "SpeechAnalysis.ProgressDecode";
    private const string LOAD_MODELS = "SpeechAnalysis.ProgressLoadModels";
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
            var original = new SpeakerWaveFile(sourcePath);
            var timing = await SpeakerPrecisionTiming.ResolveAsync(request, original, Report, cancellationToken).ConfigureAwait(false);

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
            var originUs = Microseconds(request.Range.Start);
            var precision = new SpeakerPrecisionAnalysis(original, directory, originUs, timing, request.MaximumSnapMilliseconds);
            var transcriber = request.Transcriber;
            var results = await precision.AnalyzeAsync(output, transcriber is null ? null : transcriber.RecognizeBatchAsync,
                request.TargetRoleIds is { Count: > 0 }, Report, cancellationToken,
                transcriber is { NeedsLanguageDetection: true } ? transcriber.PrimeLanguageAsync : null)
                .ConfigureAwait(false);
            Report(new(FINALIZE));
            foreach (var stem in output.Turns.Select(turn => turn.StemFile).OfType<string>())
            {
                File.Delete(Path.Combine(directory, stem));
            }
            cancellationToken.ThrowIfCancellationRequested();
            var ordered = results.OrderBy(value => value.StartTimeUs).ThenBy(value => value.EndTimeUs).ThenBy(value => value.SpeakerId, StringComparer.Ordinal)
                .Select((value, index) => value with { Index = index }).ToArray();
            var used = ordered.Select(turn => turn.SpeakerId).ToHashSet(StringComparer.Ordinal);
            var speakers = output.Speakers.Where(speaker => used.Contains(speaker.SpeakerId)).ToArray();
            var result = new SpeakerAnalysisResult(resultId, originUs, Microseconds(request.Range.End), directory, speakers, ordered)
            {
                TimingMode = timing.Mode,
                TimingFallbackReason = timing.FallbackReason
            };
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

    internal static long ToSample(long microseconds) =>
        new MediaTime(microseconds, 1_000_000).ToTimestamp(new(1, SpeakerWaveFile.SAMPLE_RATE), MediaTimeRounding.TO_EVEN).Value;

    private static long Microseconds(MediaTime time) => time.ToTimestamp(new(1, 1_000_000), MediaTimeRounding.TO_EVEN).Value;
}
