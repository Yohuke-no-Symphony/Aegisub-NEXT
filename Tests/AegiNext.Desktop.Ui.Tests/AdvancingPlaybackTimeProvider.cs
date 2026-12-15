namespace AegiNext.Desktop.Ui.Tests;

internal sealed class AdvancingPlaybackTimeProvider : TimeProvider
{
    private readonly ManualPlaybackTimeProvider clock = new();
    private long timestampOffset;

    /// <summary>The playback clock is represented by the TimeSpan scale.</summary>
    public override long TimestampFrequency => clock.TimestampFrequency;

    /// <summary>Each time a scale is read, the repeated time samples during that determination are exposed.</summary>
    public override long GetTimestamp()
    {
        return clock.GetTimestamp() + Interlocked.Increment(ref timestampOffset);
    }

    /// <summary>Returns the absolute time of the analog clock.</summary>
    public override DateTimeOffset GetUtcNow()
    {
        return DateTimeOffset.UnixEpoch.AddTicks(GetTimestamp());
    }

    /// <summary>Use the timer function of the manual clock to avoid triggering background callbacks due to time retrieval.</summary>
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        return clock.CreateTimer(callback, state, dueTime, period);
    }
}
