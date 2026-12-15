namespace AegiNext.Core.Projects;

/// <summary>The source image must have a normalized rectangle shape, with all components lying within the range of 0 to 1. Additionally, the rectangle should not be empty.</summary>
public sealed record NormalizedImageCrop(double X = 0, double Y = 0, double Width = 1, double Height = 1);
