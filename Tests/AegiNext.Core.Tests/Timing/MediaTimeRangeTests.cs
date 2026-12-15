using AegiNext.Core.Timing;

namespace AegiNext.Core.Tests.Timing;

/// <summary>
/// Verify the semi-open boundary of the subtitle area and the non-empty constraint.
/// </summary>
public sealed class MediaTimeRangeTests
{
    /// <summary>
    /// Adjacent subtitles only hit the subsequent one at the common boundary.
    /// </summary>
    [Fact]
    public void AdjacentRangesDoNotBothContainSharedBoundary()
    {
        var first = new MediaTimeRange(new MediaTime(0), new MediaTime(1));
        var second = new MediaTimeRange(new MediaTime(1), new MediaTime(2));

        Assert.True(first.Contains(first.Start));
        Assert.False(first.Contains(first.End));
        Assert.True(second.Contains(first.End));
        Assert.False(first.Contains(new MediaTime(-1)));
        Assert.False(first.Overlaps(second));
    }

    /// <summary>
    /// Negative media time is legal, and its duration is accurately maintained.
    /// </summary>
    [Fact]
    public void NegativeRangesRetainExactDurationAndOverlap()
    {
        var range = new MediaTimeRange(new MediaTime(-1001, 24000), new MediaTime(1001, 24000));
        var overlapping = new MediaTimeRange(MediaTime.Zero, new MediaTime(1));

        Assert.Equal(new MediaTime(1001, 12000), range.Duration);
        Assert.True(range.Contains(MediaTime.Zero));
        Assert.True(range.Overlaps(overlapping));
        Assert.True(overlapping.Overlaps(range));
    }

    /// <summary>
    /// Reject intervals with zero length and inverted structures.
    /// </summary>
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    public void EmptyOrReversedRangesAreRejected(long start, long end)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new MediaTimeRange(new MediaTime(start), new MediaTime(end)));
    }

    /// <summary>
    /// It is possible for endpoints that can be represented to still result in durations that cannot be represented. In such cases, a clear overflow occurs during reading.
    /// </summary>
    [Fact]
    public void DurationOutsideRepresentationRangeThrows()
    {
        var range = new MediaTimeRange(new MediaTime(long.MinValue), new MediaTime(long.MaxValue));

        Assert.True(range.Contains(MediaTime.Zero));
        Assert.Throws<OverflowException>(() => range.Duration);
    }
}
