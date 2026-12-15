using System.Numerics;

namespace AegiNext.Core.Media;

/// <summary>
/// Standardized rational numbers without units, used for frame rate, pixel ratio, color and brightness metadata. They do not replace the media timebase.
/// </summary>
public sealed record MediaRatio
{
    /// <summary>
    /// Create an exact ratio. The denominator must be a positive number. Fraction reduction does not use floating-point numbers.
    /// </summary>
    public MediaRatio(long numerator, long denominator)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(denominator);
        var divisor = (long)BigInteger.GreatestCommonDivisor(numerator, denominator);
        Numerator = numerator / divisor;
        Denominator = denominator / divisor;
    }

    public long Numerator { get; }

    public long Denominator { get; }
}
