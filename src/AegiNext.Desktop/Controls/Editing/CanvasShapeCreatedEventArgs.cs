using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Controls;

/// <summary>The new shape range in the project coordinates; the free path uses the local contour relative to the Position.</summary>
public sealed class CanvasShapeCreatedEventArgs(ShapeKind kind, ScenePoint position, double width, double height,
    PathGeometry? path = null) : EventArgs
{
    public ShapeKind Kind { get; } = kind;
    public ScenePoint Position { get; } = position;
    public double Width { get; } = width;
    public double Height { get; } = height;
    public PathGeometry? Path { get; } = path;
}
