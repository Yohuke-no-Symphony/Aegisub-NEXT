namespace AegiNext.Desktop.Controls;

/// <summary>Request to switch the stable subtitle track that hits at the beginning of the timeline. Display as Solo.</summary>
public sealed class TimelineTrackSoloEventArgs(Guid trackId) : EventArgs
{
    public Guid TrackId { get; } = trackId;
}
