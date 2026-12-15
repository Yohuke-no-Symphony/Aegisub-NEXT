using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Controls;

/// <summary>The complete result of the image trimming or shape contour gesture is committed once it is released.</summary>
public sealed class CanvasGraphicEditEventArgs(Guid layerId, LayerImage? image, LayerShape? shape) : EventArgs
{
    public Guid LayerId { get; } = layerId;
    public LayerImage? Image { get; } = image;
    public LayerShape? Shape { get; } = shape;
}
