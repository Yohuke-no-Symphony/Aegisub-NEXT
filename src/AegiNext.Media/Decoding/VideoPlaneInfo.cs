namespace AegiNext.Media.Decoding;

/// <summary>
/// Layout of individual original pixel planes; the copied result only contains valid bytes arranged in order along the display lines.
/// </summary>
public sealed record VideoPlaneInfo
{
    /// <summary>
    /// Creating the plane layout. The original stride can be negative; the number of rows in a single plane can be zero. Both the number of rows and the height must be positive values.
    /// </summary>
    public VideoPlaneInfo(int index, int rowBytes, int height, int sourceStride)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rowBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (height > 1 && Math.Abs((long)sourceStride) < rowBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceStride), "The original stride cannot be smaller than the effective row size.");
        }

        Index = index;
        RowBytes = rowBytes;
        Height = height;
        SourceStride = sourceStride;
    }

    public int Index { get; }

    public int RowBytes { get; }

    public int Height { get; }

    public int SourceStride { get; }

    public int ByteCount => checked(RowBytes * Height);
}
