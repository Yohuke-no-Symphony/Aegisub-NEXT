using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Effects;

/// <summary>Upstream affine operations within the coverage area: The result is Multiplier(t) × current upstream value + Offset(t).</summary>
public sealed record CompiledEffectChannel(AnimationTrack Multiplier, AnimationTrack Offset,
    MediaTime Start, MediaTime End, int Line, int Column)
{
    public AnimationTrackTarget Target => Multiplier.Target;
}
