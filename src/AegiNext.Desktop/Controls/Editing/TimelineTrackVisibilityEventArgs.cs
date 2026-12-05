namespace AegiNext.Desktop.Controls;

/// <summary>请求设置轨道在预览和压制中的可见性。</summary>
public sealed class TimelineTrackVisibilityEventArgs(Guid trackId, bool isHidden) : EventArgs
{
    public Guid TrackId { get; } = trackId;
    public bool IsHidden { get; } = isHidden;
}
