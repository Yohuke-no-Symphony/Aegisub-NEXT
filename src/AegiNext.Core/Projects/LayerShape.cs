using System.Text.Json.Serialization;

namespace AegiNext.Core.Projects;

/// <summary>The graphic is parameterized, or it can be a single contour path. Dimensions and rounded corners refer to individual pixels. The arrow parameters correspond to the size ratio.</summary>
public sealed record LayerShape(ShapeKind Kind, double Width, double Height, PathGeometry? Path = null)
{
    public double CornerRadius { get; init; }
    public ShapeCornerRadii? CornerRadii { get; init; }
    public double ArrowHeadRatio { get; init; } = 0.3;
    public double ArrowShaftRatio { get; init; } = 0.35;

    [JsonIgnore]
    public ShapeCornerRadii EffectiveCornerRadii => CornerRadii ??
        ShapeCornerRadii.Uniform(Kind == ShapeKind.ROUNDED_RECTANGLE ? CornerRadius : 0);
}
