namespace AegiNext.Rendering;

/// <summary>
/// Linear sRGB, pre-multiplementing with RGBA and F16; the brightness of the upper-left origin surface is neutral, with RGB=1. The brightness is determined by the reference white level.
/// </summary>
public sealed record RenderSurfaceInfo
{
    /// <summary>
    /// Explicitly specify the pixel size and reference white scale, and check the integer range for complete pixel storage.
    /// </summary>
    public RenderSurfaceInfo(int width, int height, float referenceWhiteNits)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        RenderValidation.Finite(referenceWhiteNits, nameof(referenceWhiteNits));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(referenceWhiteNits);
        Width = width;
        Height = height;
        ReferenceWhiteNits = referenceWhiteNits;
        RowBytes = checked(width * 4 * sizeof(ushort));
        ByteCount = checked(RowBytes * height);
    }

    public int Width { get; }
    public int Height { get; }
    public float ReferenceWhiteNits { get; }
    public int RowBytes { get; }
    public int ByteCount { get; }
    public int ChannelCount => ByteCount / sizeof(ushort);
}
