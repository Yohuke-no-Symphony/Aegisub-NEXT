namespace AegiNext.Core.Projects;

/// <summary>Coverage of the complete grapheme-based UTF-16 semi-open ranges and their local styles.</summary>
public sealed record SubtitleInlineSpan(int Utf16Start, int Utf16Length, SubtitleInlineStyleOverride Style);
