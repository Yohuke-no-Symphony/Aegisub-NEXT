namespace AegiNext.Core.Projects;

/// <summary>Image resources are displayed as rectangles. "Fit" differentiates between edge-filling adaptation, covering trim, and non-ratio stretching.</summary>
public sealed record LayerImage(Guid AssetId, double Width, double Height, ImageFit Fit = ImageFit.FIT)
{
    public NormalizedImageCrop Crop { get; init; } = new();
    public ImagePlayback? Playback { get; init; }
}
