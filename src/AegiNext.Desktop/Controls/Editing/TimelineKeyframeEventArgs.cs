using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Controls;

/// <summary>The selection or movement of keyframes on the effect axis is relative to the starting point of the layer.</summary>
public sealed class TimelineKeyframeEventArgs : EventArgs
{
    /// <summary>Create keyframes.</summary>
    public TimelineKeyframeEventArgs(Guid layerId, AnimationTrackTarget target, MediaTime oldTime, MediaTime newTime,
        AnimationValue? newValue = null, TimelineComponentMask components = TimelineComponentMask.FIRST)
    {
        LayerId = layerId;
        Target = target;
        OldTime = oldTime;
        NewTime = newTime;
        NewValue = newValue;
        Components = components;
    }

    /// <summary>Create keyframes for ordinary properties.</summary>
    public TimelineKeyframeEventArgs(Guid layerId, AnimationProperty property, MediaTime oldTime, MediaTime newTime,
        AnimationValue? newValue = null, TimelineComponentMask components = TimelineComponentMask.FIRST)
        : this(layerId, new AnimationTrackTarget(property), oldTime, newTime, newValue, components)
    {
    }

    public Guid LayerId { get; }
    public Guid? OperationId { get; init; }
    public bool IsOperationStart { get; init; }
    public AnimationTrackTarget Target { get; }
    public AnimationProperty Property => Target.Property;
    public MediaTime OldTime { get; }
    public MediaTime NewTime { get; }
    public AnimationValue? NewValue { get; }
    public TimelineComponentMask Components { get; }

    /// <summary>After selecting the recipient and completing the draft verification, the control can start the gesture.</summary>
    public bool SelectionAccepted { get; set; }
}
