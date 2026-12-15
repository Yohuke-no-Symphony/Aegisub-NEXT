using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Controls;

/// <summary>Time line positioning request.</summary>
public sealed class TimelineSeekEventArgs : EventArgs
{
    /// <summary>Create a positioning request.</summary>
    public TimelineSeekEventArgs(MediaTime time) => Time = time;

    public MediaTime Time { get; }
}
