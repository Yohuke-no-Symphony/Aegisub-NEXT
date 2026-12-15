namespace AegiNext.Desktop.Controls;

/// <summary>Request to open the management menu on the already hit subtitle track.</summary>
public sealed class TimelineTrackContextEventArgs(Guid? trackId) : EventArgs
{
    public Guid? TrackId { get; } = trackId;
}
