using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Controls;

/// <summary>Freeze the native properties of the three-dimensional canvas and the text range. The host should first commit the existing draft.</summary>
public sealed class CanvasSpatialGestureStartingEventArgs(Guid layerId, AnimationTrackTarget target) : EventArgs
{
    public Guid LayerId { get; } = layerId;
    public AnimationTrackTarget Target { get; } = target;
    public bool Cancel { get; set; }
    internal MediaTime? LocalTime { get; set; }
    internal bool IsKeyframe { get; set; }
}
