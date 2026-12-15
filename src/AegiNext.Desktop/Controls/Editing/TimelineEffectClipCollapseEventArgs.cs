using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Controls;

/// <summary>The request changes the independent expansion state of a special effect block.</summary>
public sealed class TimelineEffectClipCollapseEventArgs(TimelineEffectClipId id, bool isCollapsed) : EventArgs
{
    public TimelineEffectClipId Id { get; } = id;
    public bool IsCollapsed { get; } = isCollapsed;
}
