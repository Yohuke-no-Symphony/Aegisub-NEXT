using SkiaSharp;

namespace AegiNext.Rendering;

/// <summary>The logical subscripts of the shaped clusters, as well as the directed horizontal boundaries. Keep the cursor order after negative spacing is applied.</summary>
public readonly record struct ShapedTextCluster(int Utf16Start, float Start, float End)
{
    public SKRect InkBounds { get; init; }
    public float ContentEnd { get; init; }
}
