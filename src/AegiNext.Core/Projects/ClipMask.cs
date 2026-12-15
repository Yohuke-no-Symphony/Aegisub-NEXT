using System.Text.Json.Serialization;

namespace AegiNext.Core.Projects;

/// <summary>The mask that belongs only to the subtitle clip, uses native positioning and fixed local reference frames, and operates independently of the subtitle transform.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(RectangleClipMask), "RECTANGLE")]
[JsonDerivedType(typeof(VectorClipMask), "VECTOR")]
public abstract record ClipMask
{
    public bool Inverted { get; init; }
    public LayerPosition Placement { get; init; } = new();
    public MaskReferenceFrame ReferenceFrame { get; init; } = new();
    public MaskTransform Transform { get; init; } = new();
}
