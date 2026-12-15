using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Editing;

/// <summary>Edit the parent canvas, content logical boundaries, and local transforms required for the anchor; it does not hold any render resources.</summary>
public sealed record LayerPositionDraftGeometry(ScenePoint ParentSize, ScenePoint GlyphOrigin,
    ScenePoint GlyphSize, LayerTransform Transform, bool HasInk = true)
{
    /// <summary>The ratio at which the offset is calculated relative to the parent canvas pixels; defaults to 1 for both images and drawings.</summary>
    public double OffsetScale { get; init; } = 1;

    /// <summary>Convert the changes caused by normalization of the pivot into offsets in a unit system that includes rotation and scaling.</summary>
    public ScenePoint PivotDisplacement(ScenePoint previous, ScenePoint next)
    {
        var displacement = LayerPositionGeometry.PivotDisplacement(previous, next, GlyphSize, Transform);
        return new(displacement.X / OffsetScale, displacement.Y / OffsetScale);
    }
}
