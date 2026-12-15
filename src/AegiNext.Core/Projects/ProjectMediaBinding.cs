using AegiNext.Core.Timing;

namespace AegiNext.Core.Projects;

/// <summary>Bind the source media stream; Project 0 corresponds to the original media in MediaOrigin. The original PTS remains unchanged.</summary>
public sealed record ProjectMediaBinding(Guid AssetId, int? VideoStreamIndex, int? AudioStreamIndex, MediaTime MediaOrigin)
{
    public MediaTime? PlaybackOrigin { get; init; }
}
