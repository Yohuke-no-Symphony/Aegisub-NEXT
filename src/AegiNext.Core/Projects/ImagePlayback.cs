using AegiNext.Core.Timing;

namespace AegiNext.Core.Projects;

/// <summary>Image playback parameters independent of the layer's keyframes; negative offsets are allowed to preserve the phase of left-trimming.</summary>
public sealed record ImagePlayback
{
    public MediaTime SourceOffset { get; init; }
    public double Speed { get; init; } = 1;
    public ImagePlaybackMode Mode { get; init; } = ImagePlaybackMode.LOOP;
}
