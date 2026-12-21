using AegiNext.Inference;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerAnalysisResult(Guid resultId, long startTimeUs, long endTimeUs, string directory,
    IReadOnlyList<AnalyzedSpeaker> speakers, IReadOnlyList<SpeakerAnalysisTurn> turns) : IDisposable
{
    private readonly object gate = new();
    private int readers;
    private bool disposed;

    internal Guid ResultId { get; } = resultId;
    internal long StartTimeUs { get; } = startTimeUs;
    internal long EndTimeUs { get; } = endTimeUs;
    internal string OriginalAudioPath { get; } = Path.Combine(directory, SpeakerInferenceWorker.INPUT);
    internal IReadOnlyList<AnalyzedSpeaker> Speakers { get; } = speakers;
    internal IReadOnlyList<SpeakerAnalysisTurn> Turns { get; } = turns;
    internal Guid? TimingResultId { get; init; }
    internal bool TimingReused { get; init; }
    internal IReadOnlyList<KoumoriAnalysisRange> TimingCandidates { get; init; } = [];
    internal int CandidateCount => TimingCandidates.Count;
    internal string TimingMode { get; init; } = "activity_only";
    internal IReadOnlyList<SpeakerIncompatibleModel> IncompatibleModels { get; init; } = [];
    internal string? TimingFallbackReason { get; init; }
    internal IReadOnlyList<StageExecution> Executions { get; init; } = [];
    internal string? ComputeFallbackReason { get; init; }

    internal async Task WriteExcerptAsync(int turnIndex, bool isolated, string destination, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            readers++;
        }
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var turn = Turns[turnIndex];
            var path = isolated
                ? turn.IsolatedAudioPath ?? throw new InvalidOperationException("No isolated audio is available for this turn.")
                : OriginalAudioPath;
            var source = new SpeakerWaveFile(path);
            var offset = isolated ? turn.StemStartSample : 0;
            await source.CopyRangeAsync(turn.StartSample - offset, turn.EndSample - offset, destination, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            lock (gate)
            {
                if (--readers == 0 && disposed)
                {
                    Directory.Delete(directory, recursive: true);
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
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
