namespace AegiNext.Inference;

/// <summary>Samples process-specific hardware counters around a provider's core inference call.</summary>
public sealed class NpuExecutionProbe : IDisposable
{
    private readonly List<DxCoreAdapter> adapters = DxCoreAdapter.OpenNpus();
    private readonly List<(DxCoreAdapter Adapter, uint Engine, ulong Time)> samples = [];
    private static int active;
    private static long overlap;
    private readonly long generation;
    private bool disposed;

    private NpuExecutionProbe()
    {
        generation = Interlocked.Read(ref overlap);
        if (Interlocked.Increment(ref active) > 1)
        {
            Interlocked.Increment(ref overlap);
        }
        foreach (var adapter in adapters)
        {
            var count = adapter.EngineCount;
            for (uint engine = 0; engine < count; engine++)
            {
                if (adapter.ReadTime(engine) is { } time)
                {
                    samples.Add((adapter, engine, time));
                }
            }
        }
    }

    /// <summary>Starts a measurement for this process. Concurrent stages cannot verify one another.</summary>
    public static NpuExecutionProbe Start() => new();

    public bool Verified => !disposed && samples.Any(sample => sample.Adapter.ReadTime(sample.Engine) > sample.Time)
        && generation == Interlocked.Read(ref overlap);

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        Interlocked.Decrement(ref active);
        foreach (var adapter in adapters)
        {
            adapter.Dispose();
        }
    }
}
