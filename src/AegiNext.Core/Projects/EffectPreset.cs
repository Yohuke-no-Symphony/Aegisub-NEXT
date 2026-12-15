using System.Collections.Immutable;

namespace AegiNext.Core.Projects;

/// <summary>Reusable local animations, motion paths, and mix settings; subtitle clips retain their own mask geometry.</summary>
public sealed record EffectPreset(Guid Id, string Name, ImmutableArray<AnimationTrack> Tracks,
    MotionPath? MotionPath = null, BlendMode Blend = BlendMode.NORMAL);
