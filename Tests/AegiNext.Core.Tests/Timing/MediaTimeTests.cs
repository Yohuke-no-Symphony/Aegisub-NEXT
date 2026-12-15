using AegiNext.Core.Timing;

namespace AegiNext.Core.Tests.Timing;

/// <summary>
/// Verified the precise timing calculations, default values, and the limited range of representations.
/// </summary>
public sealed class MediaTimeTests
{
    /// <summary>
    /// The equivalent fractions must have the same equality and hashing behavior as the default zero value.
    /// </summary>
    [Fact]
    public void EquivalentFractionsHaveCanonicalEquality()
    {
        Assert.Equal(new MediaTime(1, 2), new MediaTime(2, 4));
        Assert.Equal(new MediaTime(-1, 2), new MediaTime(-2, 4));
        Assert.Equal(new MediaTime(1, 2).GetHashCode(), new MediaTime(2, 4).GetHashCode());
        Assert.Equal(MediaTime.Zero, default);
        Assert.Equal(default, new MediaTime(0, long.MaxValue));
        Assert.Equal(1, default(MediaTime).Denominator);
        Assert.Equal(new MediaTime(0, 1).GetHashCode(), default(MediaTime).GetHashCode());
    }

    /// <summary>
    /// Rejecting non-positive denominators during construction.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(long.MinValue)]
    public void NonPositiveDenominatorsAreRejected(long denominator)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new MediaTime(1, denominator));
    }

    /// <summary>
    /// The fractional frame rate remains accurate even after being accumulated through integer operations.
    /// </summary>
    [Theory]
    [InlineData(24000)]
    [InlineData(30000)]
    public void FractionalFrameDurationsDoNotAccumulateDrift(long frameRateNumerator)
    {
        var frameDuration = new MediaTime(1001, frameRateNumerator);
        var total = MediaTime.Zero;

        for (var frame = 0; frame < frameRateNumerator; frame++)
        {
            total += frameDuration;
        }

        Assert.Equal(new MediaTime(1001), total);
        Assert.Equal(new MediaTime(1001 * 60 * 60), frameDuration * (frameRateNumerator * 60 * 60));
    }

    /// <summary>
    /// When the intermediate integer exceeds the maximum value of the long data type, it is still necessary to simplify the number before determining the final result.
    /// </summary>
    [Fact]
    public void LargeIntermediateValuesAreReducedBeforeOverflowChecks()
    {
        var nearOne = new MediaTime(long.MaxValue - 1, long.MaxValue);

        Assert.Equal(new MediaTime(1), nearOne + new MediaTime(1, long.MaxValue));
        Assert.Equal(new MediaTime(long.MaxValue - 1), nearOne * long.MaxValue);
        Assert.Equal(new MediaTime(1), new MediaTime(long.MinValue) / long.MinValue);
        Assert.Equal(MediaTime.Zero, new MediaTime(long.MinValue) - new MediaTime(long.MinValue));
        Assert.Equal(new MediaTime(long.MinValue / 2), new MediaTime(long.MinValue, 2));
    }

    /// <summary>
    /// It's important to avoid losing any time differences that cannot be expressed as floating-point numbers.
    /// </summary>
    [Fact]
    public void OrderingPreservesDifferencesBeyondDoublePrecision()
    {
        var earlier = new MediaTime(long.MaxValue - 1, long.MaxValue);
        var later = new MediaTime(1);

        Assert.True(earlier < later);
        Assert.True(later > earlier);
        Assert.True(earlier <= later);
        Assert.True(later >= earlier);
        Assert.True(new MediaTime(long.MinValue) < new MediaTime(long.MaxValue));
        Assert.Equal(0, earlier.CompareTo(new MediaTime(long.MaxValue - 1, long.MaxValue)));
    }

    /// <summary>
    /// Results that fall outside the boundaries of the finite representation domain must be explicitly handled by throwing an overflow exception.
    /// </summary>
    [Fact]
    public void UnrepresentableResultsThrowOverflow()
    {
        Assert.Throws<OverflowException>(() => new MediaTime(long.MaxValue) + new MediaTime(1));
        Assert.Throws<OverflowException>(() => -new MediaTime(long.MinValue));
        Assert.Throws<OverflowException>(() => new MediaTime(1, long.MaxValue) / 2);
        Assert.Throws<OverflowException>(() => new MediaTime(long.MaxValue).ToTimeSpan(MediaTimeRounding.TO_EVEN));
        Assert.Throws<DivideByZeroException>(() => new MediaTime(1) / 0);
    }

    /// <summary>
    /// The two extreme values of TimeSpan also need to be calculated precisely.
    /// </summary>
    [Theory]
    [InlineData(long.MinValue)]
    [InlineData(long.MaxValue)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public void TimeSpanRoundTripsExactly(long ticks)
    {
        var source = TimeSpan.FromTicks(ticks);

        Assert.Equal(source, MediaTime.FromTimeSpan(source).ToTimeSpan(MediaTimeRounding.TO_EVEN));
    }

    /// <summary>
    /// Both positive and negative midpoints, as well as non-midpoint times, follow the quantization rules specified by the caller.
    /// </summary>
    [Theory]
    [InlineData(1, 2, MediaTimeRounding.TO_EVEN, 0)]
    [InlineData(3, 2, MediaTimeRounding.TO_EVEN, 2)]
    [InlineData(5, 2, MediaTimeRounding.TO_EVEN, 2)]
    [InlineData(-1, 2, MediaTimeRounding.TO_EVEN, 0)]
    [InlineData(-3, 2, MediaTimeRounding.TO_EVEN, -2)]
    [InlineData(-5, 2, MediaTimeRounding.TO_EVEN, -2)]
    [InlineData(8, 3, MediaTimeRounding.TO_EVEN, 3)]
    [InlineData(-8, 3, MediaTimeRounding.TO_EVEN, -3)]
    [InlineData(1, 3, MediaTimeRounding.TO_EVEN, 0)]
    [InlineData(-1, 3, MediaTimeRounding.TO_EVEN, 0)]
    [InlineData(4, 3, MediaTimeRounding.TO_EVEN, 1)]
    [InlineData(-4, 3, MediaTimeRounding.TO_EVEN, -1)]
    [InlineData(5, 2, MediaTimeRounding.TOWARD_ZERO, 2)]
    [InlineData(-5, 2, MediaTimeRounding.TOWARD_ZERO, -2)]
    [InlineData(5, 2, MediaTimeRounding.FLOOR, 2)]
    [InlineData(-5, 2, MediaTimeRounding.FLOOR, -3)]
    [InlineData(5, 2, MediaTimeRounding.CEILING, 3)]
    [InlineData(-5, 2, MediaTimeRounding.CEILING, -2)]
    public void QuantizationUsesExplicitRounding(long numerator, long denominator, MediaTimeRounding rounding,
        long expected)
    {
        var time = new MediaTime(numerator, denominator * TimeSpan.TicksPerSecond);

        Assert.Equal(expected, time.ToTimeSpan(rounding).Ticks);
    }

    /// <summary>
    /// Even if the time falls exactly on a whole number scale, it is necessary to reject any strategies that involve unknown rounding methods.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void UnknownRoundingIsRejectedBeforeExactDivision(long seconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new MediaTime(seconds).ToTimeSpan((MediaTimeRounding)99));
    }

    /// <summary>
    /// Only after performing the rounding operation, it is checked whether the final timestamp exceeds the long range.
    /// </summary>
    [Fact]
    public void QuantizationChecksOverflowAfterRounding()
    {
        var time = new MediaTime(6148914691236517205, 2);
        var timeBase = new MediaTimeBase(1, 3);

        Assert.Equal(long.MaxValue, time.ToTimestamp(timeBase, MediaTimeRounding.TOWARD_ZERO).Value);
        Assert.Equal(long.MaxValue, time.ToTimestamp(timeBase, MediaTimeRounding.FLOOR).Value);
        Assert.Throws<OverflowException>(() => time.ToTimestamp(timeBase, MediaTimeRounding.TO_EVEN));
        Assert.Throws<OverflowException>(() => time.ToTimestamp(timeBase, MediaTimeRounding.CEILING));
    }

    /// <summary>
    /// Negative divisors and zero still need to be normalized. Additionally, proper handling of overflows caused by negative minimum values is necessary.
    /// </summary>
    [Fact]
    public void NegativeDivisorsPreserveCanonicalValues()
    {
        Assert.Equal(new MediaTime(3, 4), new MediaTime(-3, 2) / -2);
        Assert.Equal(MediaTime.Zero, MediaTime.Zero / long.MinValue);
        Assert.Throws<OverflowException>(() => new MediaTime(long.MinValue) / -1);
    }
}
