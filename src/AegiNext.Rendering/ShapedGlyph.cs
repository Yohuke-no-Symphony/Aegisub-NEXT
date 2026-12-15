using System.Numerics;

namespace AegiNext.Rendering;

/// <summary>
/// Glyph ID within the character, source text UTF-16 cluster subscripts and relative baseline position; a cluster can contain multiple characters.
/// </summary>
public readonly record struct ShapedGlyph(ushort GlyphId, int Utf16Cluster, Vector2 Position);
