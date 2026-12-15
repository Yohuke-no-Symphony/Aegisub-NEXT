using AegiNext.Core.Timing;

namespace AegiNext.Media.Playback;

/// <summary>Specify the time range for early decoding, as well as the number of original frames that remain unallocated and the amount of pixel memory available.</summary>
public sealed record VideoPreparationOptions
{
    /// <summary>Create a default preparation budget for up to two frames, with a delay of 250 milliseconds, and a total of 128 MiB original frames.</summary>
    public VideoPreparationOptions(int pendingCapacity = 2, long maximumPendingBytes = 128L * 1024 * 1024,
        MediaTime? maximumAhead = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pendingCapacity);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumPendingBytes, pendingCapacity);
        var ahead = maximumAhead ?? new MediaTime(250, 1000);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ahead, MediaTime.Zero);
        PendingCapacity = pendingCapacity;
        MaximumPendingBytes = maximumPendingBytes;
        MaximumAhead = ahead;
    }

    public int PendingCapacity { get; }
    public long MaximumPendingBytes { get; }
    public MediaTime MaximumAhead { get; }
}
