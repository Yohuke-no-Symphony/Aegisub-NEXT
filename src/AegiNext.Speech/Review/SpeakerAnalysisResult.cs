using AegiNext.Core.Timing;
using AegiNext.Inference;
using AegiNext.Koumori;

namespace AegiNext.Speech;

public sealed class SpeakerAnalysisResult(Guid resultId, long startTimeUs, long endTimeUs, string directory,
    IReadOnlyList<AnalyzedSpeaker> speakers, IReadOnlyList<SpeakerAnalysisTurn> turns) : IDisposable
{
    private readonly object gate = new();
    private int readers;
    private bool disposed;

    public Guid ResultId { get; } = resultId;
    public long StartTimeUs { get; } = startTimeUs;
    public long EndTimeUs { get; } = endTimeUs;
    public string OriginalAudioPath { get; } = Path.Combine(directory, SpeakerInferencePipeline.INPUT);
    public IReadOnlyList<AnalyzedSpeaker> Speakers { get; } = speakers;
    public IReadOnlyList<SpeakerAnalysisTurn> Turns { get; } = turns;
    public string? OverlapWarning { get; init; }
    public KoumoriAnalysisResult? JointTiming { get; init; }
    public Guid? TimingResultId { get; init; }
    public bool TimingReused { get; init; }
    public IReadOnlyList<KoumoriAnalysisRange> TimingCandidates { get; init; } = [];
    public int CandidateCount => TimingCandidates.Count;
    public string TimingMode { get; init; } = "activity_only";
    public IReadOnlyList<SpeakerIncompatibleModel> IncompatibleModels { get; init; } = [];
    public string? TimingFallbackReason { get; init; }
    public IReadOnlyList<StageExecution> Executions { get; init; } = [];
    public string? ComputeFallbackReason { get; init; }

    public Task WriteExcerptAsync(int turnIndex, bool isolated, string destination, CancellationToken cancellationToken) =>
        WriteExcerptAsync(turnIndex, isolated, destination, cancellationToken, null);

    public async Task WriteExcerptAsync(int turnIndex, bool isolated, string destination, CancellationToken cancellationToken,
        MediaTimeRange? editedRange)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            readers++;
        }
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (editedRange is not null && !isolated)
            {
                var original = new SpeakerWaveFile(OriginalAudioPath);
                var range = SpeakerTimingRanges.OnProjectGrid(editedRange);
                var origin = SpeakerTimingRanges.Sample(new MediaTime(StartTimeUs, 1_000_000));
                await original.CopyRangeAsync(Math.Max(0, range.StartSample - origin),
                    Math.Min(original.SampleCount, range.EndSample - origin), destination, cancellationToken).ConfigureAwait(false);
                return;
            }
            var turn = Turns[turnIndex];
            var path = isolated
                ? turn.IsolatedAudioPath ?? throw new InvalidOperationException("No isolated audio is available for this turn.")
                : OriginalAudioPath;
            var source = new SpeakerWaveFile(path);
            var offset = isolated ? turn.StemStartSample : 0;
            var start = isolated && turn.StemEndSample.HasValue ? turn.StemStartSample : turn.StartSample;
            var end = isolated ? turn.StemEndSample ?? turn.EndSample : turn.EndSample;
            await source.CopyRangeAsync(start - offset, end - offset, destination, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            lock (gate)
            {
                if (--readers == 0 && disposed)
                {
                    ScratchDirectoryCleanup.TryRemove(directory);
                }
            }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            if (readers == 0)
            {
                ScratchDirectoryCleanup.TryRemove(directory);
            }
        }
    }
}
