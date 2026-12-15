using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Core.Effects;

/// <summary>The complete compilation result includes animated output, declared intervals, and generated ranges; the preparation layer has cleared the replaced source tracks.</summary>
public sealed record EffectScriptCompilation(ImmutableArray<AnimationTrack> Tracks,
    ImmutableArray<EffectScriptInterval> Intervals)
{
    public ProjectLayer? PreparedLayer { get; init; }
    public SubtitleLine? Subtitle { get; init; }
}
