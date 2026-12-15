using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Controls;

/// <summary>The complete vector or perspective distance values for the three-dimensional controller when targeting a specific object are only released once the gesture is completed.</summary>
public sealed class CanvasSpatialEditEventArgs(Guid layerId, AnimationTrackTarget target, AnimationValue value) : EventArgs
{
    public Guid LayerId { get; } = layerId;
    public AnimationTrackTarget Target { get; } = target;
    public AnimationValue Value { get; } = value;
}
