using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Controls;

/// <summary>The local layer data after the canvas dragging is completed; one transaction is committed per drag.</summary>
public sealed class CanvasLayerEditEventArgs : EventArgs
{
    /// <summary>Create layer transformations, path settings, and optional shape dimensions for editing.</summary>
    public CanvasLayerEditEventArgs(Guid layerId, LayerTransform transform, MotionPath? path, LayerShape? shape = null)
    {
        LayerId = layerId;
        Transform = transform;
        Path = path;
        Shape = shape;
    }

    public Guid LayerId { get; }
    public LayerTransform Transform { get; }
    public MotionPath? Path { get; }
    public LayerShape? Shape { get; }
}
