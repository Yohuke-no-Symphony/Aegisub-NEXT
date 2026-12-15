namespace AegiNext.Core.Projects;

/// <summary>Anchor layers are positioned using normalized anchors, normalized axes, and pixel offsets of the parent canvas. This does not change the content size of the layers.</summary>
public record LayerPosition
{
    public ScenePoint Anchor { get; init; }
    public ScenePoint Pivot { get; init; }
    public ScenePoint Offset { get; init; }
}
