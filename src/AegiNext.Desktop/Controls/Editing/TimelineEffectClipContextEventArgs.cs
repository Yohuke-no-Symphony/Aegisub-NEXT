using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Controls;

/// <summary>Request to open a context menu for an effect block.</summary>
public sealed class TimelineEffectClipContextEventArgs(TimelineEffectClipId id, MediaTime? keyframeTime = null,
    Guid? operationId = null, bool isOperationStart = false) : EventArgs
{
    public TimelineEffectClipId Id { get; } = id;
    public MediaTime? KeyframeTime { get; } = keyframeTime;
    public Guid? OperationId { get; } = operationId;
    public bool IsOperationStart { get; } = isOperationStart;
}
