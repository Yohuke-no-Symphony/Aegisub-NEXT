namespace AegiNext.Rendering.Images;

/// <summary>The decoding budget shared by image import, thumbnail generation, and scene rendering.</summary>
public static class ImageDecodeLimits
{
    private const long MAXIMUM_ENCODED_BYTES = 256L * 1024 * 1024;
    private const long MAXIMUM_PIXELS = 33177600;
    private const int MAXIMUM_FRAME_COUNT = 100000;

    public static long MaximumEncodedBytes => MAXIMUM_ENCODED_BYTES;
    public static long MaximumPixels => MAXIMUM_PIXELS;
    public static int MaximumFrameCount => MAXIMUM_FRAME_COUNT;
}
