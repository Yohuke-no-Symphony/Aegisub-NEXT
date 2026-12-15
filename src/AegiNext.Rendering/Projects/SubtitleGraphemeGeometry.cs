using SkiaSharp;

namespace AegiNext.Rendering.Projects;

/// <summary>The logical selection of complete graphemes, as well as the cursors on both sides; within each grapheme, the same cluster is allocated a certain width for advancement.</summary>
public sealed record SubtitleGraphemeGeometry(int Utf16Start, int Utf16Length, int LineIndex,
    SKRect Bounds, SKRect LeadingCaret, SKRect TrailingCaret)
{
    public SKMatrix LocalToVisible { get; init; } = SKMatrix.Identity;
    public SKRect? UntransformedBounds { get; init; }
    internal ProjectiveMapping? ProjectionMapping { get; init; }

    /// <summary>Maps a visible layout point back to its source grapheme. Rejects points behind the projection and singular mappings.</summary>
    public bool TryUnmapVisiblePoint(SKPoint point, out SKPoint original)
    {
        if (ProjectionMapping is { } projection)
        {
            return projection.TryUnmap(point, out original);
        }
        if (LocalToVisible.TryInvert(out var inverse))
        {
            original = inverse.MapPoint(point);
            return float.IsFinite(original.X) && float.IsFinite(original.Y);
        }
        original = default;
        return false;
    }
}
