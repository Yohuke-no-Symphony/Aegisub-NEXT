using AegiNext.Rendering;

namespace AegiNext.Media;

/// <summary>
/// An immutable frame for upload with tightly packed, premultiplied RGBA Half pixels in linear sRGB and explicit luminance metadata.
/// </summary>
public sealed class HdrFrame
{
    private readonly Half[] pixels;

    /// <summary>
    /// Validates and copies the entire frame. sourcePeakNits must cover the peak unpremultiplied RGB value within a 0.1% F16 quantization tolerance.
    /// </summary>
    public HdrFrame(RenderSurfaceInfo info, ReadOnlySpan<Half> pixels, float sourcePeakNits)
    {
        ArgumentNullException.ThrowIfNull(info);
        if (pixels.Length != info.ChannelCount)
        {
            throw new ArgumentException("The number of pixels does not match the frame size.", nameof(pixels));
        }

        if (!float.IsFinite(sourcePeakNits) || sourcePeakNits <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sourcePeakNits));
        }

        for (var i = 0; i < pixels.Length; i += 4)
        {
            for (var channel = 0; channel < 4; channel++)
            {
                if (!Half.IsFinite(pixels[i + channel]))
                {
                    throw new ArgumentException("Pixel components must be finite.", nameof(pixels));
                }
            }

            var alpha = (float)pixels[i + 3];
            if (alpha is < 0 or > 1)
            {
                throw new ArgumentException("The value of alpha must be within the range [0,1].", nameof(pixels));
            }

            if (alpha.Equals(0) && (pixels[i] != (Half)0 || pixels[i + 1] != (Half)0 || pixels[i + 2] != (Half)0))
            {
                throw new ArgumentException("Fully transparent premultiplied pixels must be transparent black.", nameof(pixels));
            }

            for (var channel = 0; channel < 3; channel++)
            {
                if ((double)(float)pixels[i + channel] * info.ReferenceWhiteNits > (double)sourcePeakNits * alpha * 1.001)
                {
                    throw new ArgumentException("The declared content peak must cover the unpremultiplied RGB values in the frame.", nameof(sourcePeakNits));
                }
            }
        }

        Info = info;
        SourcePeakNits = sourcePeakNits;
        this.pixels = pixels.ToArray();
    }

    public RenderSurfaceInfo Info { get; }
    public float SourcePeakNits { get; }
    public ReadOnlySpan<Half> Pixels => pixels;
}
