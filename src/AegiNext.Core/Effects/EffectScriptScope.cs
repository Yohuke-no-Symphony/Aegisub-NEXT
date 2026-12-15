using System.Collections.Immutable;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Effects;

/// <summary>The scope of the naming function, its grouping, startup sequence, and independent time periods.</summary>
public sealed record EffectScriptScope(string Name, EffectScriptTargetSelector Target,
    ImmutableArray<EffectScriptSegment> Segments, int Line = 0, int Column = 1)
{
    public EffectScriptUnit Unit { get; init; } = new(EffectScriptUnitKind.GROUP);
    public MediaTime Delay { get; init; } = MediaTime.Zero;
    public MediaTime Stagger { get; init; } = MediaTime.Zero;
    public EffectScriptOrder Order { get; init; } = EffectScriptOrder.FORWARD;
    public SubtitleAnimationState State { get; init; } = SubtitleAnimationState.NORMAL;
}
