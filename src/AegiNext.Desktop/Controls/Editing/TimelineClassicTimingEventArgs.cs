using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Controls;

/// <summary>This is a classic method of timing the current main subtitle with a single boundary modification.</summary>
public sealed class TimelineClassicTimingEventArgs(Guid cueId, MediaTime time, bool isStart) : EventArgs
{
    public Guid CueId { get; } = cueId;
    public MediaTime Time { get; } = time;
    public bool IsStart { get; } = isStart;
}
