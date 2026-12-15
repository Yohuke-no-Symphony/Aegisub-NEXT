using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Core.Effects;

/// <summary>A read-only temporary range and affine channel compiled from one instance; not saved to native manual tracks.</summary>
public sealed record CompiledEffectScript(ImmutableArray<SubtitleAnimationRange> Ranges,
    ImmutableArray<CompiledEffectChannel> Channels);
