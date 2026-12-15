namespace AegiNext.Rendering.Fonts;

/// <summary>A pure, theme-independent font preview system; Alpha represents a tightly packed, single-channel font coverage of eight characters.</summary>
public sealed class FontNamePreview
{
    /// <summary>Create a snapshot of the glyph with a physical pixel size that matches the DIP presentation size, and copy the caller's coverage data.</summary>
    public FontNamePreview(int pixelWidth, int pixelHeight, double logicalWidth, double logicalHeight,
        ReadOnlyMemory<byte> alpha)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelHeight);
        if (!double.IsFinite(logicalWidth) || logicalWidth <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(logicalWidth));
        }

        if (!double.IsFinite(logicalHeight) || logicalHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(logicalHeight));
        }

        if (alpha.Length != checked(pixelWidth * pixelHeight))
        {
            throw new ArgumentException("The glyph coverage buffer length must match the preview's pixel dimensions.", nameof(alpha));
        }

        PixelWidth = pixelWidth;
        PixelHeight = pixelHeight;
        LogicalWidth = logicalWidth;
        LogicalHeight = logicalHeight;
        Alpha = alpha.ToArray();
    }

    public int PixelWidth { get; }
    public int PixelHeight { get; }
    public double LogicalWidth { get; }
    public double LogicalHeight { get; }
    public ReadOnlyMemory<byte> Alpha { get; }
}
