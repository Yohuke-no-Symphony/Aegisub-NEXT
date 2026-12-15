using AegiNext.Core.Projects;
using SkiaSharp;

namespace AegiNext.Rendering.Projects;

/// <summary>The layout run that does not hold native glyph resources; the baseline and ink boundary use subtitle local coordinates.</summary>
public sealed record SubtitleTextRunGeometry(int Utf16Start, int Utf16Length, int LineIndex,
    SubtitleStyle Style, SKPoint Baseline, SKRect Bounds)
{
    public string ResolvedFontFamily { get; init; } = string.Empty;
    public SubtitleFontVariant? ResolvedFontVariant { get; init; }
}
