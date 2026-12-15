namespace AegiNext.Media.Preview;

/// <summary>
/// SDR mode limits the display to square pixels; scaling does not alter the original decoded frame.
/// </summary>
public sealed record SdrPreviewOptions
{
    internal const int MAXIMUM_PIXELS = 16_777_216;

    /// <summary>
    /// Specify the preview boundaries; by default, it will be adjusted to 1280 × 720, maintaining the ratio of the image after trimming according to the proportions determined by SAR.
    /// </summary>
    public SdrPreviewOptions(int maximumWidth = 1280, int maximumHeight = 720)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumHeight);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumWidth, 8192);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumHeight, 8192);
        if ((long)maximumWidth * maximumHeight > MAXIMUM_PIXELS)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumWidth), "The preview output exceeds the maximum pixel count allowed.");
        }

        MaximumWidth = maximumWidth;
        MaximumHeight = maximumHeight;
    }

    public int MaximumWidth { get; }

    public int MaximumHeight { get; }

    /// <summary>
    /// It is allowed to convert standard BT.709 SDR video frames into the preview format for continuous playback.
    /// </summary>
    public bool OptimizeForPlayback { get; init; }
}
