using System.Diagnostics;
using AegiNext.Application.Tasks;
using AegiNext.Core.Timing;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Koumori;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerAnalysisEngine
{
    private const string DECODE = "SpeechAnalysis.ProgressDecode";
    private const string FINALIZE = "SpeechAnalysis.ProgressFinalize";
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

            var snapshot = request.VoiceSnapshot;
            var input = new SpeakerInferenceRequest(request.Models, request.References, request.TargetRoleIds,
                timing.Ranges, snapshot?.Templates, snapshot?.Batch.Hits, Backend: request.SpeakerBackend);
            var output = await SpeakerWorkerClient.RunAsync(directory, input, Report, cancellationToken).ConfigureAwait(false);
            if (snapshot is not null && output.Computed is { Count: > 0 } vectors)
            {
                await snapshot.Cache.WriteAsync(snapshot.Batch, vectors, cancellationToken).ConfigureAwait(false);
            }
            original.DeleteDiarizationContext();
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
                IncompatibleModels = snapshot?.IncompatibleModels ?? [],
                TimingResultId = timing.TimingResultId,
                TimingReused = timing.Reused,
                TimingCandidates = timing.Ranges ?? [],
                TimingMode = timing.Mode,
                Executions = timing.Reused ? output.Executions : [.. timing.Executions, .. output.Executions],
                ComputeFallbackReason = output.ComputeFallbackReason,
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
