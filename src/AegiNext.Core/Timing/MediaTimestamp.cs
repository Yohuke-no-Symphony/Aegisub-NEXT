namespace AegiNext.Core.Timing;

/// <summary>
/// Retain the original media timestamps of PTS and the time base; equality indicates the same source values, not just the same time.
/// </summary>
public sealed record MediaTimestamp
{
    /// <summary>
    /// Create a native timestamp; the undefined PTS markers in the native library must be recognized by the media adapter.
    /// </summary>
    public MediaTimestamp(long value, MediaTimeBase timeBase)
    {
        ArgumentNullException.ThrowIfNull(timeBase);
        Value = value;
        TimeBase = timeBase;
    }

    public long Value { get; }

    public MediaTimeBase TimeBase { get; }

    /// <summary>
    /// Precisely convert to rational seconds, without modifying the original PTS.
    /// </summary>
    public MediaTime ToMediaTime()
    {
        return new MediaTime(TimeBase.Numerator, TimeBase.Denominator) * Value;
    }
}
