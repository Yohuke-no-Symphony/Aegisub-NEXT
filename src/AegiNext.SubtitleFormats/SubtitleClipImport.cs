using System.Collections.Immutable;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.SubtitleFormats;

/// <summary>The atomic clips imported in subtitle format include: text, layer transforms, project coordinates masks, and property animations.</summary>
public sealed record SubtitleClipImport(SubtitleLine Line, ClipMask? Mask, ImmutableArray<AnimationTrack> Tracks, MediaTime ContentOffset = default)
{
    public LayerTransform Transform { get; init; } = new();
}
