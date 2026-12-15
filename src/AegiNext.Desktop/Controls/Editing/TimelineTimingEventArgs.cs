using AegiNext.Core.Editing;
using AegiNext.Core.Timing;
using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Controls;

/// <summary>A single operation for moving, trimming, or explicitly stretching the time.</summary>
public sealed class TimelineTimingEventArgs : EventArgs
{
    /// <summary>Save the original and final ranges for the application layer to commit the undo records in edit mode.</summary>
    public TimelineTimingEventArgs(Guid id, MediaTime originalStart, MediaTime start, MediaTime end, TimelineEditMode mode, bool isMove)
    {
        Id = id;
        OriginalStart = originalStart;
        Start = start;
        End = end;
        Mode = mode;
        IsMove = isMove;
    }

    public Guid Id { get; }
    public MediaTime OriginalStart { get; }
    public MediaTime Start { get; }
    public MediaTime End { get; }
    public TimelineEditMode Mode { get; }
    public bool IsMove { get; }
    public Guid? SubtitleId { get; init; }
    public Guid? TrackId { get; init; }
    public ProjectDocument? ExpectedDocument { get; init; }
}
