using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Controls;

/// <summary>Request to select the effect block. The recipient will complete the draft validation and then accept it.</summary>
public sealed class TimelineEffectClipSelectionEventArgs(TimelineEffectClipId id) : EventArgs
{
    public TimelineEffectClipId Id { get; } = id;
    public bool SelectionAccepted { get; set; }
}
