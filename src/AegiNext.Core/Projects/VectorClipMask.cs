using System.Collections.Immutable;

namespace AegiNext.Core.Projects;

/// <summary>Closed Bezier cuts filled with non-zero surrounding rules along the contour direction.</summary>
public sealed record VectorClipMask : ClipMask
{
    public ImmutableArray<MaskContour> Contours { get; init; } = [];
}
