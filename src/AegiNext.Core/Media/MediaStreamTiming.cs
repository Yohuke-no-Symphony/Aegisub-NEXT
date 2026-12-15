using AegiNext.Core.Timing;

namespace AegiNext.Core.Media;

/// <summary>
/// The original scale and the number of seconds for independent reporting; unknown values are not padded with zeros. The reported duration does not represent the exact playable range.
/// </summary>
public sealed record MediaStreamTiming
{
    public MediaTimeBase? TimeBase { get; init; }

    public long? StartPts { get; init; }

    public MediaTimestamp? StartTimestamp => StartPts is { } value && TimeBase is { } timeBase
        ? new(value, timeBase)
        : null;

    public long? DurationTicks { get; init; }

    public MediaTime? ReportedStart { get; init; }

    public MediaTime? ReportedDuration { get; init; }
}
