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
    public Guid? TimingResultId { get; init; }
    public bool TimingReused { get; init; }
    public IReadOnlyList<KoumoriAnalysisRange> TimingCandidates { get; init; } = [];
    public int CandidateCount => TimingCandidates.Count;
    public string TimingMode { get; init; } = "activity_only";
    public IReadOnlyList<SpeakerIncompatibleModel> IncompatibleModels { get; init; } = [];
    public string? TimingFallbackReason { get; init; }
    public IReadOnlyList<StageExecution> Executions { get; init; } = [];
    public string? ComputeFallbackReason { get; init; }

    public async Task WriteExcerptAsync(int turnIndex, bool isolated, string destination, CancellationToken cancellationToken)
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
