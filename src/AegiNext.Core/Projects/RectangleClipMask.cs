namespace AegiNext.Core.Projects;

/// <summary>The rectangular cut is defined using the upper left and lower right corners of the mask's coordinates.</summary>
public sealed record RectangleClipMask : ClipMask
{
    public ScenePoint TopLeft { get; init; }
    public ScenePoint BottomRight { get; init; }
}
