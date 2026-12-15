using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Controls;

/// <summary>Complete values and fixed Clip identities for the project coordinates draft.</summary>
public sealed class CanvasMaskEditEventArgs(Guid layerId, ClipMask mask, Guid? nodeId = null) : EventArgs
{
    public Guid LayerId { get; } = layerId;
    public ClipMask Mask { get; } = mask;
    public Guid? NodeId { get; } = nodeId;
}
