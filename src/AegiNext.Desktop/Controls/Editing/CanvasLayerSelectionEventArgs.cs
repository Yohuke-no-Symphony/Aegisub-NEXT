namespace AegiNext.Desktop.Controls;

/// <summary>The selected clip that hits the target in real scenarios.</summary>
public sealed class CanvasLayerSelectionEventArgs(Guid layerId) : EventArgs
{
    public Guid LayerId { get; } = layerId;
}
