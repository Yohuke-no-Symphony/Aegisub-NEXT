namespace AegiNext.Core.Media;

/// <summary>
/// For each mastering display metadata entry, the colorfulness and brightness in cd/m² are maintained with precise ratios. The source of these values is indicated by the stream or frame container.
/// </summary>
public sealed record MediaMasteringDisplayInfo
{
    public MediaRatio? RedX { get; init; }

    public MediaRatio? RedY { get; init; }

    public MediaRatio? GreenX { get; init; }

    public MediaRatio? GreenY { get; init; }

    public MediaRatio? BlueX { get; init; }

    public MediaRatio? BlueY { get; init; }

    public MediaRatio? WhitePointX { get; init; }

    public MediaRatio? WhitePointY { get; init; }

    public MediaRatio? MinLuminance { get; init; }

    public MediaRatio? MaxLuminance { get; init; }
}
