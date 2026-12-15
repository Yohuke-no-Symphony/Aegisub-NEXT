namespace AegiNext.Media.Preview;

/// <summary>
/// Independent square pixels sRGB, opaque BGRA8 are used to display images. The rows are arranged closely together, from top to bottom.
/// </summary>
public sealed class SdrVideoFrame
{
    /// <summary>
    /// The layout has been verified, and the input values have been copied. Any subsequent changes to the input array will not affect the image.
    /// </summary>
    public SdrVideoFrame(int width, int height, byte[] pixels) : this(width, height, pixels, false)
    {
    }

    private SdrVideoFrame(int width, int height, byte[] pixels, bool takeOwnership)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if ((long)width * height > SdrPreviewOptions.MAXIMUM_PIXELS)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The preview image exceeds the maximum pixel count allowed.");
        }

        if (pixels.Length != checked(width * height * 4))
        {
            throw new ArgumentException("The BGRA8 data length does not match the image dimensions.", nameof(pixels));
        }

        for (var index = 3; index < pixels.Length; index += 4)
        {
            if (pixels[index] != byte.MaxValue)
            {
                throw new ArgumentException("The SDR video preview must be opaque.", nameof(pixels));
            }
        }

        Width = width;
        Height = height;
        Pixels = takeOwnership ? pixels : pixels.ToArray();
    }

    public int Width { get; }

    public int Height { get; }

    public ReadOnlyMemory<byte> Pixels { get; }

    private SdrVideoFrame(SdrVideoFrame source)
    {
        Width = source.Width;
        Height = source.Height;
        Pixels = source.Pixels;
    }

    /// <summary>Create independent image identities and share immutable pixels, so that the time and synthesis status of each preview delivery can be recorded separately.</summary>
    public SdrVideoFrame CreateView()
    {
        return new(this);
    }

    internal static SdrVideoFrame FromOwnedPixels(int width, int height, byte[] pixels)
    {
        return new(width, height, pixels, true);
    }
}
