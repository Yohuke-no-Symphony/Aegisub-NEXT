using System.Collections.Immutable;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Effects;

/// <summary>Fixed duration segments, or free segments allocated based on weights; empty segments retain the attribute values of the previous segment.</summary>
public sealed record EffectScriptSegment(string Name, MediaTime? FixedDuration, decimal FlexWeight,
    ImmutableArray<EffectScriptKeyframe> Keyframes, int Line = 0, int Column = 1)
{
    public int RepeatCount { get; init; } = 1;
    public bool PingPong { get; init; }
    public MediaTime? CycleDuration { get; init; }
}
