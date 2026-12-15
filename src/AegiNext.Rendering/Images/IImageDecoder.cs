using SkiaSharp;

namespace AegiNext.Rendering.Images;

/// <summary>Unify image preprocessing and pixel decoding. All methods read the content starting from the current position and retain the ownership of the input stream.</summary>
public interface IImageDecoder
{
    /// <summary>Check the format and budget, and return information on size, duration, and cycles.</summary>
    ImageMetadata Probe(Stream stream);

    /// <summary>Decodes the complete composite frame. The returned image will be released by the calling party.</summary>
    SKImage DecodeFrame(Stream stream, int frameIndex);

    /// <summary>Generate thumbnail images of the first frame. The returned images should be released by the caller.</summary>
    SKImage CreateThumbnail(Stream stream, int maximumDimension);
}
