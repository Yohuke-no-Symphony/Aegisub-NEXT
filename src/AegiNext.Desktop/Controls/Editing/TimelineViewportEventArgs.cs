using AegiNext.Desktop.Editing;

namespace AegiNext.Desktop.Controls;

/// <summary>Only the editing window is changed, while the project or playback time remains unchanged.</summary>
public sealed class TimelineViewportEventArgs(TimelineViewport viewport, bool isUserInitiated = true) : EventArgs
{
    public TimelineViewport Viewport { get; } = viewport;

    /// <summary>It differentiates between user navigation and layout/selection-related processes, allowing the caller to manage the playback status.</summary>
    public bool IsUserInitiated { get; } = isUserInitiated;
}
