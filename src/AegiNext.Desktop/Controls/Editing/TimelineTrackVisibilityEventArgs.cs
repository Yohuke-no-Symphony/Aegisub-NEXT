namespace AegiNext.Desktop.Controls;

/// <summary>Request to set the visibility of tracks during preview and rendering video export.</summary>
public sealed class TimelineTrackVisibilityEventArgs(Guid trackId, bool isHidden) : EventArgs
{
    public Guid TrackId { get; } = trackId;
    public bool IsHidden { get; } = isHidden;
}
