namespace AegiNext.Core.Timing;

/// <summary>
/// The subtitle can be displayed during the non-empty half-open time interval [Start, End). Negative media times and subtitle overlaps are allowed.
/// </summary>
public sealed record MediaTimeRange
{
    /// <summary>
    /// An interval where the creation end time is strictly later than the start time.
    /// </summary>
    public MediaTimeRange(MediaTime start, MediaTime end)
    {
        if (end <= start)
        {
            throw new ArgumentOutOfRangeException(nameof(end), end, "The end time must be later than the start time.");
        }

        Start = start;
        End = end;
    }

    public MediaTime Start { get; }

    public MediaTime End { get; }

    public MediaTime Duration => End - Start;

    /// <summary>
    /// Determine whether the time falls within the half-open interval.
    /// </summary>
    public bool Contains(MediaTime time)
    {
        return time >= Start && time < End;
    }

    /// <summary>
    /// Determine whether there is any intersection between two intervals that has a positive length.
    /// </summary>
    public bool Overlaps(MediaTimeRange other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Start < other.End && other.Start < End;
    }
}
