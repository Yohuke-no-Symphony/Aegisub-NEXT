namespace AegiNext.Core.Projects;

/// <summary>Independent animations for translation, scaling, and angle rotation, which are superimposed on the native positioning of the mask.</summary>
public sealed record MaskTransform
{
    public ScenePoint Position { get; init; }
    public ScenePoint Scale { get; init; } = new(1, 1);
    public double Rotation { get; init; }
}
