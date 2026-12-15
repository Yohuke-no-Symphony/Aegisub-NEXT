namespace AegiNext.Media.Analysis;

/// <summary>Fairly allocate decoding tasks among multiple audio sessions, as well as the DSP's CPU quota.</summary>
public sealed class AudioAnalysisWorkerBudget : IDisposable
{
    private const int MAXIMUM_FOREGROUND_STREAK = 3;
    private readonly Lock gate = new();
    private readonly LinkedList<AudioAnalysisWorkerRequest> pending = new();
    private readonly HashSet<object> playbackOwners = new(ReferenceEqualityComparer.Instance);
    private readonly int processorCount;
    private int maximumWorkers;
    private int activeWorkers;
    private int foregroundStreak;
    private object? lastForegroundOwner;
    private object? lastBackgroundOwner;
    private bool disposed;

    /// <summary>Create a shared budget; zero indicates automatic retention of available interaction capacity.</summary>
    public AudioAnalysisWorkerBudget(int maximumWorkers = 0) : this(maximumWorkers, Environment.ProcessorCount)
    {
    }

    internal AudioAnalysisWorkerBudget(int maximumWorkers, int processorCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(processorCount);
        this.processorCount = processorCount;
        this.maximumWorkers = NormalizeMaximum(maximumWorkers);
    }

    public int MaximumWorkers
    {
        get
        {
            lock (gate)
            {
                return EffectiveMaximum;
            }
        }
    }

    private int EffectiveMaximum => playbackOwners.Count == 0 ? maximumWorkers : 1;

    /// <summary>When there are multiple windows active, one analysis task is retained. Once the last window stops running, the configured parallelism is restored.</summary>
    public void SetPlaybackActive(object owner, bool active)
    {
        ArgumentNullException.ThrowIfNull(owner);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (active)
            {
                playbackOwners.Add(owner);
            }
            else if (playbackOwners.Remove(owner))
            {
                GrantPending();
            }
        }
    }

    public int ActiveWorkers
    {
        get
        {
            lock (gate)
            {
                return activeWorkers;
            }
        }
    }

    /// <summary>The total parallel processing capacity has been updated. Reducing the upper limit will not interrupt any tasks that are already allocated quotas.</summary>
    public void UpdateMaximumWorkers(int value)
    {
        var normalized = NormalizeMaximum(value);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            maximumWorkers = normalized;
            GrantPending();
        }
    }

    /// <summary>Apply for a CPU quota. Priorities are given to foreground processes, and sessions of the same priority are allocated in a round-robin manner.</summary>
    public ValueTask<AudioAnalysisWorkerLease> AcquireAsync(object owner, bool foreground = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(owner);
        cancellationToken.ThrowIfCancellationRequested();
        AudioAnalysisWorkerRequest request;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            request = new(this, owner, foreground, cancellationToken);
            request.Node = pending.AddLast(request);
            GrantPending();
        }
        return WaitForRequestAsync(request);
    }

    /// <summary>All pending queue requests have been canceled. The quotas for the tasks that have already been executed can still be released normally.</summary>
    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            foreach (var request in pending)
            {
                request.Node = null;
                request.Completion.TrySetCanceled(new(true));
            }
            pending.Clear();
            playbackOwners.Clear();
            lastForegroundOwner = null;
            lastBackgroundOwner = null;
        }
    }

    internal void Release()
    {
        lock (gate)
        {
            activeWorkers--;
            if (!disposed)
            {
                GrantPending();
            }
        }
    }

    private static async ValueTask<AudioAnalysisWorkerLease> WaitForRequestAsync(AudioAnalysisWorkerRequest request)
    {
        using var registration = request.CancellationToken.UnsafeRegister(static state =>
        {
            var pendingRequest = (AudioAnalysisWorkerRequest)state!;
            pendingRequest.Budget.Cancel(pendingRequest);
        }, request);
        return await request.Completion.Task.ConfigureAwait(false);
    }

    private void Cancel(AudioAnalysisWorkerRequest request)
    {
        lock (gate)
        {
            if (request.Node is null)
            {
                return;
            }
            pending.Remove(request.Node);
            request.Node = null;
            request.Completion.TrySetCanceled(request.CancellationToken);
            GrantPending();
        }
    }

    private void GrantPending()
    {
        while (activeWorkers < EffectiveMaximum && pending.Count != 0)
        {
            var foreground = pending.Any(static request => request.Foreground) &&
                (foregroundStreak < MAXIMUM_FOREGROUND_STREAK || pending.All(static request => request.Foreground));
            var previousOwner = foreground ? lastForegroundOwner : lastBackgroundOwner;
            var node = pending.First;
            LinkedListNode<AudioAnalysisWorkerRequest>? first = null;
            while (node is not null)
            {
                if (node.Value.Foreground == foreground)
                {
                    first ??= node;
                    if (!ReferenceEquals(node.Value.Owner, previousOwner))
                    {
                        break;
                    }
                }
                node = node.Next;
            }
            node ??= first!;
            var request = node.Value;
            pending.Remove(node);
            request.Node = null;
            activeWorkers++;
            if (foreground)
            {
                foregroundStreak = Math.Min(MAXIMUM_FOREGROUND_STREAK, foregroundStreak + 1);
                lastForegroundOwner = request.Owner;
            }
            else
            {
                foregroundStreak = 0;
                lastBackgroundOwner = request.Owner;
            }
            request.Completion.TrySetResult(new(this));
        }
    }

    private int NormalizeMaximum(int value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 1024);
        return value == 0 ? Math.Min(4, Math.Max(1, processorCount - 2)) : Math.Clamp(value, 1, Math.Max(1, processorCount - 1));
    }
}
