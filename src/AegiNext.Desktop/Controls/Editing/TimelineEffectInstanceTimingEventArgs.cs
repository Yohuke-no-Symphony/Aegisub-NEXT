using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Controls;

/// <summary>Complete the movement or trim of the content in the effect block, and freeze the project snapshot.</summary>
public sealed class TimelineEffectInstanceTimingEventArgs(TimelineEffectClipId id, MediaTime start,
    MediaTime end, ProjectDocument expectedDocument) : EventArgs
{
    public TimelineEffectClipId Id { get; } = id;
    public MediaTime Start { get; } = start;
    public MediaTime End { get; } = end;
    public ProjectDocument ExpectedDocument { get; } = expectedDocument;
}
