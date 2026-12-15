using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Controls;

/// <summary>Commits one timing range edit using the subtitle, content offset, and linked editing mode captured on pointer press.</summary>
public sealed class KaraokeClipRangeEventArgs(SubtitleLine baselineLine, MediaTime animationOffset,
    Guid clipId, MediaTime start, MediaTime end, bool isTimingLinked = false) : EventArgs
{
    public SubtitleLine BaselineLine { get; } = baselineLine;
    public MediaTime AnimationOffset { get; } = animationOffset;
    public Guid SubtitleId => BaselineLine.Id;
    public Guid ClipId { get; } = clipId;
    public MediaTime Start { get; } = start;
    public MediaTime End { get; } = end;
    /// <summary>The timing mechanism becomes frozen when pressed.</summary>
    public bool IsTimingLinked { get; } = isTimingLinked;
}
