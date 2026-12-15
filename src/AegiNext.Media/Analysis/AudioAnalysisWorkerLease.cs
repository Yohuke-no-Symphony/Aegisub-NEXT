namespace AegiNext.Media.Analysis;

/// <summary>A shared CPU quota. Once released, it allows the next audio task to continue.</summary>
public sealed class AudioAnalysisWorkerLease : IDisposable
{
    private AudioAnalysisWorkerBudget? budget;

    internal AudioAnalysisWorkerLease(AudioAnalysisWorkerBudget budget)
    {
        this.budget = budget;
    }

    /// <summary>Release quota; Repeated calls will not result in duplicate returns.</summary>
    public void Dispose()
    {
        Interlocked.Exchange(ref budget, null)?.Release();
    }
}
