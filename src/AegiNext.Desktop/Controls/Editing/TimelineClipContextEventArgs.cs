using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Controls;

/// <summary>The stable clips, tracks, and projects are selected by right-clicking on the timeline.</summary>
public sealed class TimelineClipContextEventArgs(Guid? trackId, Guid? layerId, MediaTime time) : EventArgs
{
    public Guid? TrackId { get; } = trackId;
    public Guid? LayerId { get; } = layerId;
    public MediaTime Time { get; } = time;
}
