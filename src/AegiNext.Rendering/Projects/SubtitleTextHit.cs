namespace AegiNext.Rendering.Projects;

/// <summary>The subtitle's grapheme safety hit result at the given position; Utf16Offset represents the actual insertion point.</summary>
public sealed record SubtitleTextHit(int Utf16Offset, int GraphemeStart, int GraphemeLength, bool IsTrailing);
