using System.Diagnostics;
using System.Text.Json;
using AegiNext.Application.Tasks;
using AegiNext.Core.Timing;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Koumori;
using AegiNext.Media.Processes;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerAnalysisEngine
{
    private const string DECODE = "SpeechAnalysis.ProgressDecode";
    private const string LOAD_MODELS = "SpeechAnalysis.ProgressLoadModels";
    private const string FINALIZE = "SpeechAnalysis.ProgressFinalize";
    private static readonly TimeSpan timeout = TimeSpan.FromHours(24);
    private static readonly TimeSpan inactivityTimeout = TimeSpan.FromMinutes(5);

    internal static async Task<SpeakerAnalysisResult> AnalyzeAsync(SpeakerAnalysisRequest request,
        CancellationToken cancellationToken, Func<string, CancellationToken, Task<SpeakerPrecisionTiming>>? prepareInput = null)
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
            Report(new(DECODE));
            var sourcePath = Path.Combine(directory, SpeakerInferenceWorker.INPUT);
            var timing = await (prepareInput is null
                ? PrepareStandaloneAsync(request, sourcePath, Report, cancellationToken)
                : prepareInput(sourcePath, cancellationToken)).ConfigureAwait(false);
            var original = new SpeakerWaveFile(sourcePath);

            var input = Path.Combine(directory, "request.json");
            await File.WriteAllBytesAsync(input, JsonSerializer.SerializeToUtf8Bytes(new SpeakerInferenceRequest(request.Models, request.References,
                request.TargetRoleIds, timing.Ranges)), cancellationToken)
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
            original.DeleteDiarizationContext();
            File.Delete(input);
            File.Delete(outputPath);
            Report(new(FINALIZE));
            var ordered = SpeakerTimingAlignment.Align(output.Turns, timing.Ranges, original.SampleCount, request.Range, directory,
                request.MaximumSnapMilliseconds, request.TargetRoleIds is { Count: > 0 }, cancellationToken,
                output.Speakers, output.SentenceSpeakers);
            if (timing.CandidateIndices.Count > 0)
            {
                ordered = ordered.Select(turn => turn with
                {
                    CandidateIndices = turn.CandidateIndices.Select(index => timing.CandidateIndices[index]).ToArray()
                }).ToArray();
            }
            var used = ordered.Select(turn => turn.SpeakerId).ToHashSet(StringComparer.Ordinal);
            var speakers = output.Speakers.Where(speaker => used.Contains(speaker.SpeakerId)).ToArray();
            var result = new SpeakerAnalysisResult(resultId, Microseconds(request.Range.Start), Microseconds(request.Range.End),
                directory, speakers, ordered)
            {
                TimingResultId = timing.TimingResultId,
                TimingReused = timing.Reused,
                TimingCandidates = timing.Ranges ?? [],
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

    private static async Task<SpeakerPrecisionTiming> PrepareStandaloneAsync(SpeakerAnalysisRequest request,
        string sourcePath, Action<AegiTaskProgress> report, CancellationToken token)
    {
        await using var audio = await KoumoriMediaSource.OpenAsync(request.MediaPath, request.AudioStreamIndex,
            request.MediaOrigin, request.MediaDuration ?? request.Range.End, Path.ChangeExtension(sourcePath, ".f32"),
            token).ConfigureAwait(false);
        var timing = await SpeakerPrecisionTiming.ResolveAsync(request, audio, report, token).ConfigureAwait(false);
        await SpeakerWaveFile.WriteAnalysisInputAsync(sourcePath, audio, SpeakerTimingRanges.OnProjectGrid(request.Range),
            (done, total) => report(new(DECODE, done, total)), token).ConfigureAwait(false);
        return timing;
    }

    private static long Microseconds(MediaTime time) => time.ToTimestamp(new(1, 1_000_000), MediaTimeRounding.TO_EVEN).Value;
}
