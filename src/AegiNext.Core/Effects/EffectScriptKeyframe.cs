using AegiNext.Core.Projects;

namespace AegiNext.Core.Effects;

/// <summary>The attribute value of the normalized position within a segment; the interpolation method controls the interval to the next keyframe.</summary>
public sealed record EffectScriptKeyframe(decimal Progress, EffectScriptProperty Property, EffectScriptValue Value,
    KeyframeInterpolation Interpolation = KeyframeInterpolation.LINEAR, int Line = 0, int Column = 1)
{
    public EffectScriptNodeSelector? NodeSelector { get; init; }
    public double Exponent { get; init; } = 1;
}
