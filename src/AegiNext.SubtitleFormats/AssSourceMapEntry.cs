namespace AegiNext.SubtitleFormats;

/// <summary>ASS Correspondence between the source range and the text display range of UTF-16; the display length of tags is zero.</summary>
public sealed record AssSourceMapEntry(int SourceStart, int SourceLength, int Utf16Start, int Utf16Length);
