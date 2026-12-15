using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Controls;

/// <summary>After completing the rearrangement request for the track head dragging, the original immutable project identity is retained.</summary>
public sealed class TimelineTrackReorderEventArgs(Guid trackId, int index, ProjectDocument expectedDocument) : EventArgs
{
    public Guid TrackId { get; } = trackId;
    public int Index { get; } = index;
    public ProjectDocument ExpectedDocument { get; } = expectedDocument;
}
