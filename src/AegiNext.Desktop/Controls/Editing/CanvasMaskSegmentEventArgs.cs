namespace AegiNext.Desktop.Controls;

/// <summary>Request for freezing the identities of subtitle, contour, and line segment start nodes in subdivision.</summary>
public sealed class CanvasMaskSegmentEventArgs(Guid layerId, Guid contourId, Guid nodeId, double progress = 0.5) : EventArgs
{
    public Guid LayerId { get; } = layerId;
    public Guid ContourId { get; } = contourId;
    public Guid NodeId { get; } = nodeId;
    public double Progress { get; } = progress;
}
