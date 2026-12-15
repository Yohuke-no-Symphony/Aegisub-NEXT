using System.Globalization;
using System.Numerics;

namespace AegiNext.Core.Timing;

/// <summary>
/// The precise time is represented in standardized rational seconds. The default value is zero. Any results that exceed the allowed range will cause an overflow exception to be thrown.
/// </summary>
public readonly record struct MediaTime : IComparable<MediaTime>
{
    private readonly long denominatorMinusOne;

    /// <summary>
    /// Use molecular expressions and denominators that are strictly positive to create precise timestamps.
    /// </summary>
    public MediaTime(long numerator, long denominator = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(denominator);

        var divisor = (long)BigInteger.GreatestCommonDivisor(numerator, denominator);
        Numerator = numerator / divisor;
        denominatorMinusOne = denominator / divisor - 1;
    }

    private MediaTime(BigInteger numerator, BigInteger denominator)
    {
        if (denominator.Sign < 0)
        {
            numerator = -numerator;
            denominator = -denominator;
        }

        var divisor = BigInteger.GreatestCommonDivisor(numerator, denominator);
        Numerator = checked((long)(numerator / divisor));
        denominatorMinusOne = checked((long)(denominator / divisor)) - 1;
    }

    public static MediaTime Zero => default;

    public long Numerator { get; }

    public long Denominator => denominatorMinusOne + 1;

    /// <summary>
    /// Exact conversion of TimeSpan, no floating-point seconds involved.
    /// </summary>
    public static MediaTime FromTimeSpan(TimeSpan value)
    {
        return new(value.Ticks, TimeSpan.TicksPerSecond);
    }

    /// <summary>
    /// Quantized to the TimeSpan scale according to the explicit rounding strategy.
    /// </summary>
    public TimeSpan ToTimeSpan(MediaTimeRounding rounding)
    {
        return TimeSpan.FromTicks(ToTimestamp(MediaTimeBase.TimeSpanTicks, rounding).Value);
    }

    /// <summary>
    /// Generate new media timestamps according to the specified time base and rounding strategy.
    /// </summary>
    public MediaTimestamp ToTimestamp(MediaTimeBase timeBase, MediaTimeRounding rounding)
    {
        ArgumentNullException.ThrowIfNull(timeBase);

        var numerator = (BigInteger)Numerator * timeBase.Denominator;
        var denominator = (BigInteger)Denominator * timeBase.Numerator;
        return new(Round(numerator, denominator, rounding), timeBase);
    }

    /// <inheritdoc />
    public int CompareTo(MediaTime other)
    {
        return ((BigInteger)Numerator * other.Denominator).CompareTo((BigInteger)other.Numerator * Denominator);
    }

    /// <inheritdoc />
    public override string ToString()
    {
        return string.Create(CultureInfo.InvariantCulture, $"{Numerator}/{Denominator} s");
    }

    /// <summary>
    /// Perform precise addition, and check the representation range after simplifying the fractions.
    /// </summary>
    public static MediaTime operator +(MediaTime left, MediaTime right)
    {
        return new(
            (BigInteger)left.Numerator * right.Denominator + (BigInteger)right.Numerator * left.Denominator,
            (BigInteger)left.Denominator * right.Denominator);
    }

    /// <summary>
    /// Perform precise subtraction operations. Avoid negating the minimum value of the long type beforehand.
    /// </summary>
    public static MediaTime operator -(MediaTime left, MediaTime right)
    {
        return new(
            (BigInteger)left.Numerator * right.Denominator - (BigInteger)right.Numerator * left.Denominator,
            (BigInteger)left.Denominator * right.Denominator);
    }

    /// <summary>
    /// Return to the opposite time.
    /// </summary>
    public static MediaTime operator -(MediaTime value)
    {
        return new(-(BigInteger)value.Numerator, value.Denominator);
    }

    /// <summary>
    /// Multiply the exact number by an integer.
    /// </summary>
    public static MediaTime operator *(MediaTime value, long multiplier)
    {
        return new((BigInteger)value.Numerator * multiplier, value.Denominator);
    }

    /// <summary>
    /// Perform precise division by a non-zero integer.
    /// </summary>
    public static MediaTime operator /(MediaTime value, long divisor)
    {
        if (divisor == 0)
        {
            throw new DivideByZeroException();
        }

        return new(value.Numerator, (BigInteger)value.Denominator * divisor);
    }

    /// <summary>
    /// Determine whether the time on the left side is earlier than that on the right side.
    /// </summary>
    public static bool operator <(MediaTime left, MediaTime right)
    {
        return left.CompareTo(right) < 0;
    }

    /// <summary>
    /// Determine whether the time on the left side is later than that on the right side.
    /// </summary>
    public static bool operator >(MediaTime left, MediaTime right)
    {
        return left.CompareTo(right) > 0;
    }

    /// <summary>
    /// Determine whether the time on the left side is not later than that on the right side.
    /// </summary>
    public static bool operator <=(MediaTime left, MediaTime right)
    {
        return left.CompareTo(right) <= 0;
    }

    /// <summary>
    /// Determine whether the time on the left side is earlier than or not than that on the right side.
    /// </summary>
    public static bool operator >=(MediaTime left, MediaTime right)
    {
        return left.CompareTo(right) >= 0;
    }

    private static long Round(BigInteger numerator, BigInteger denominator, MediaTimeRounding rounding)
    {
        if (!Enum.IsDefined(rounding))
        {
            throw new ArgumentOutOfRangeException(nameof(rounding), rounding, "Unknown time rounding policy.");
        }

        var quotient = BigInteger.DivRem(numerator, denominator, out var remainder);

        if (!remainder.IsZero)
        {
            var increment = rounding switch
            {
                MediaTimeRounding.TOWARD_ZERO => 0,
                MediaTimeRounding.FLOOR => remainder.Sign < 0 ? -1 : 0,
                MediaTimeRounding.CEILING => remainder.Sign > 0 ? 1 : 0,
                MediaTimeRounding.TO_EVEN => RoundToEven(quotient, remainder, denominator),
                _ => throw new ArgumentOutOfRangeException(nameof(rounding))
            };

            quotient += increment;
        }

        return checked((long)quotient);
    }

    private static int RoundToEven(BigInteger quotient, BigInteger remainder, BigInteger denominator)
    {
        var midpointComparison = (BigInteger.Abs(remainder) * 2).CompareTo(denominator);
        return midpointComparison > 0 || (midpointComparison == 0 && !quotient.IsEven) ? remainder.Sign : 0;
    }
}
