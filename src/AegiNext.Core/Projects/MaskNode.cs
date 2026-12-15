namespace AegiNext.Core.Projects;

/// <summary>Stable mask node; The position uses the local coordinates of the mask, and the two control handles store the offset relative to the node.</summary>
public sealed record MaskNode
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public ScenePoint Position { get; init; }
    public ScenePoint InHandle { get; init; }
    public ScenePoint OutHandle { get; init; }
}
