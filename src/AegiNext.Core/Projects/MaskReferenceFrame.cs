namespace AegiNext.Core.Projects;

/// <summary>The fixed local positioning frame is captured during the creation of masks. This reference frame remains unchanged regardless of node editing or shape changes.</summary>
public sealed record MaskReferenceFrame
{
    public ScenePoint Origin { get; init; }
    public ScenePoint Size { get; init; } = new(1, 1);
}
