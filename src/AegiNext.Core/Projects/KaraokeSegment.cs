using AegiNext.Core.Timing;

namespace AegiNext.Core.Projects;

/// <summary>Select the complete text element using the range of UTF-16; The highlight remains active relative to the content of the subtitle layer after selection.</summary>
public sealed record KaraokeSegment(int Utf16Start, int Utf16Length, MediaTime Start, MediaTime End, SceneColor HighlightColor)
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public KaraokeHighlightKind HighlightKind { get; init; } = KaraokeHighlightKind.SWEEP;
}
