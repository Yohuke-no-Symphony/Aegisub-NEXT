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
    internal string TimingMode { get; init; } = "activity_only";
    internal string? TimingFallbackReason { get; init; }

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
            if (isolated)
            {
                var stem = new SpeakerWaveFile(turn.IsolatedAudioPath ??
                    throw new InvalidOperationException("No isolated audio is available for this turn."));
                await stem.CopyRangeAsync(0, stem.SampleCount, destination, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var source = new SpeakerWaveFile(OriginalAudioPath);
                await source.CopyRangeAsync(SpeakerAnalysisEngine.ToSample(turn.StartTimeUs - StartTimeUs),
                    Math.Min(source.SampleCount, SpeakerAnalysisEngine.ToSample(turn.EndTimeUs - StartTimeUs)), destination, cancellationToken)
                    .ConfigureAwait(false);
            }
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
