namespace AegiNext.Core.Timing;

/// <summary>
/// The positive rational number of seconds corresponding to each media scale; use this value instead of frame rate as the media time base.
/// </summary>
public sealed record MediaTimeBase
{
    /// <summary>
    /// Create and standardize media with strictly positive values.
    /// </summary>
    public MediaTimeBase(long numerator, long denominator)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(numerator);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(denominator);

        var time = new MediaTime(numerator, denominator);
        Numerator = time.Numerator;
        Denominator = time.Denominator;
    }

    public static MediaTimeBase TimeSpanTicks { get; } = new(1, TimeSpan.TicksPerSecond);

    public long Numerator { get; }

    public long Denominator { get; }
}
