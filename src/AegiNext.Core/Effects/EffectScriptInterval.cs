using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Effects;

/// <summary>The script specifies the time interval for the actual declaration of the complete animation target and the source location of the diagnosis.</summary>
public sealed record EffectScriptInterval(AnimationTrackTarget Target, MediaTime Start, MediaTime End,
    int Line, int Column)
{
    public int ComponentMask { get; init; }
}
