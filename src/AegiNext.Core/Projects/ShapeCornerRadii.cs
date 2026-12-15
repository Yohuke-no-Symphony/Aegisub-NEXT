using System.Text.Json.Serialization;

namespace AegiNext.Core.Projects;

/// <summary>The local pixel radius of the four corners, stored in a clockwise order.</summary>
public sealed record ShapeCornerRadii(double TopLeft, double TopRight, double BottomRight, double BottomLeft)
{
    [JsonIgnore]
    public bool IsUniform => TopLeft == TopRight && TopLeft == BottomRight && TopLeft == BottomLeft;

    /// <summary>Create shapes with equal radii in all four corners.</summary>
    public static ShapeCornerRadii Uniform(double radius) => new(radius, radius, radius, radius);
}
