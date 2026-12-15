using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Controls;

/// <summary>A single rolling adjustment is used for sharing boundaries between adjacent clips on the same track: The end of the previous clip and the start of the next clip are moved to the new boundary simultaneously.</summary>
public sealed class TimelineClipRollEventArgs(Guid leftId, Guid rightId, MediaTime boundary, ProjectDocument? expectedDocument)
    : EventArgs
{
    public Guid LeftId { get; } = leftId;
    public Guid RightId { get; } = rightId;
    public MediaTime Boundary { get; } = boundary;
    public ProjectDocument? ExpectedDocument { get; } = expectedDocument;
}
