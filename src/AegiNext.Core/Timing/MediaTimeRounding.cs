namespace AegiNext.Core.Timing;

/// <summary>
/// Time quantization strategies: TO_EVEN rounded to nearest integer with even midpoint; TOWARD_ZERO towards zero; FLOOR towards negative infinity; CEILING towards positive infinity.
/// </summary>
public enum MediaTimeRounding
{
    TO_EVEN,
    TOWARD_ZERO,
    FLOOR,
    CEILING
}
