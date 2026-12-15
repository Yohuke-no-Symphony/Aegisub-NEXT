using AegiNext.Core.Timing;

namespace AegiNext.Core.Tests.Timing;

/// <summary>
/// Verify the mapping of the original media timestamp, time base, and project time.
/// </summary>
public sealed class MediaTimestampTests
{
    /// <summary>
    /// The time base must be strictly positive.
    /// </summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(-1, 1)]
    [InlineData(1, 0)]
    [InlineData(1, -1)]
    public void NonPositiveTimeBasesAreRejected(long numerator, long denominator)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new MediaTimeBase(numerator, denominator));
    }

    /// <summary>
    /// Different sources at the same time should not be combined into the same original timestamp.
    /// </summary>
    [Fact]
    public void TimestampRepresentationIsDistinctFromTimeEquality()
    {
        var video = new MediaTimestamp(90000, new MediaTimeBase(1, 90000));
        var audio = new MediaTimestamp(48000, new MediaTimeBase(1, 48000));

        Assert.NotEqual(video, audio);
        Assert.Equal(video.ToMediaTime(), audio.ToMediaTime());
        Assert.Equal(new MediaTimeBase(1, 90000), new MediaTimeBase(2, 180000));
        Assert.Equal(90000, video.Value);
    }

    /// <summary>
    /// The minimum value for long is a valid integer at the domain level. The native undefined marker is recognized by the media adapter.
    /// </summary>
    [Fact]
    public void MinimumTimestampCanBeReducedWithoutIntermediateOverflow()
    {
        var timestamp = new MediaTimestamp(long.MinValue, new MediaTimeBase(3, 4));

        Assert.Equal(new MediaTime(long.MinValue / 4 * 3), timestamp.ToMediaTime());
    }

    /// <summary>
    /// The VFR frame must use the actual PTS value. After mapping, unequal frame spacing should be retained.
    /// </summary>
    [Fact]
    public void VariableFrameRateMappingPreservesOriginalSpacing()
    {
        var timeBase = new MediaTimeBase(1, 1000);
        var source = new[] { 9000L, 9033L, 9083L, 9100L };
        var mapping = new MediaTimelineMapping(new MediaTimestamp(source[0], timeBase).ToMediaTime());
        var times = source.Select(value => mapping.ToProjectTime(new MediaTimestamp(value, timeBase).ToMediaTime()))
            .ToArray();

        Assert.Equal(new[] { MediaTime.Zero, new MediaTime(33, 1000), new MediaTime(83, 1000), new MediaTime(1, 10) },
            times);
        Assert.Equal(new MediaTime(33, 1000), times[1] - times[0]);
        Assert.Equal(new MediaTime(50, 1000), times[2] - times[1]);
        Assert.Equal(new MediaTime(17, 1000), times[3] - times[2]);

        for (var index = 0; index < source.Length; index++)
        {
            Assert.Equal(source[index],
                mapping.ToMediaTime(times[index]).ToTimestamp(timeBase, MediaTimeRounding.TO_EVEN).Value);
        }
    }

    /// <summary>
    /// Both the positive and negative origins, as well as the zero origin, must be determined with great precision.
    /// </summary>
    [Theory]
    [InlineData(-7)]
    [InlineData(0)]
    [InlineData(7)]
    public void TimelineMappingRoundTripsAcrossOrigins(long origin)
    {
        var mapping = new MediaTimelineMapping(new MediaTime(origin, 3));
        var time = new MediaTime(-123456789, 90000);

        Assert.Equal(time, mapping.ToMediaTime(mapping.ToProjectTime(time)));
        Assert.Equal(time, default(MediaTimelineMapping).ToProjectTime(time));
    }

    /// <summary>
    /// When the origin is mapped to zero, it is allowed for mathematical intermediate values to be greater than "long".
    /// </summary>
    [Fact]
    public void MinimumOriginMapsToZero()
    {
        var origin = new MediaTime(long.MinValue);

        Assert.Equal(MediaTime.Zero, new MediaTimelineMapping(origin).ToProjectTime(origin));
    }

    /// <summary>
    /// When requantifying time, it is necessary to explicitly specify the target time interval and the rounding strategy to be used.
    /// </summary>
    [Fact]
    public void TimestampQuantizationUsesTargetTimeBase()
    {
        var time = new MediaTime(1, 24);
        var timeBase = new MediaTimeBase(1, 1000);

        Assert.Equal(41, time.ToTimestamp(timeBase, MediaTimeRounding.FLOOR).Value);
        Assert.Equal(42, time.ToTimestamp(timeBase, MediaTimeRounding.CEILING).Value);
        Assert.Equal(timeBase, time.ToTimestamp(timeBase, MediaTimeRounding.TO_EVEN).TimeBase);
    }

    /// <summary>
    /// When this parameter is not provided, the time cannot be interpreted as zero time or as an implicit unit of seconds.
    /// </summary>
    [Fact]
    public void MissingTimeBaseIsRejected()
    {
        Assert.Throws<ArgumentNullException>(() => new MediaTimestamp(0, null!));
        Assert.Throws<ArgumentNullException>(() => MediaTime.Zero.ToTimestamp(null!, MediaTimeRounding.TO_EVEN));
    }
}
