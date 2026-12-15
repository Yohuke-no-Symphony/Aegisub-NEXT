namespace AegiNext.Core.Projects;

/// <summary>The visual highlight of the complete grapheme range is independent of the timing group and the enabled status.</summary>
public sealed record SubtitleKaraokeStyleSpan(int Utf16Start, int Utf16Length,
    KaraokeVisualStyleOverride? ActiveStyle = null, KaraokeVisualStyleOverride? InactiveStyle = null);
