namespace AegiNext.Desktop.Controls;

/// <summary>Frozen subtitle clip and mask node identities in the canvas editing request.</summary>
public sealed class CanvasMaskNodeEventArgs(Guid layerId, Guid nodeId) : EventArgs
{
    public Guid LayerId { get; } = layerId;
    public Guid NodeId { get; } = nodeId;
}
