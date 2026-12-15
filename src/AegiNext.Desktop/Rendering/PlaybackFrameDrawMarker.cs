using AegiNext.Media.Preview;
using Avalonia;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;

namespace AegiNext.Desktop.Rendering;

internal sealed class PlaybackFrameDrawMarker(Rect bounds, SdrVideoFrame frame, Action<SdrVideoFrame, string>? drawn,
    PlaybackPauseHandoff? handoff, PlaybackCanvasPresenter? presenter) : ICustomDrawOperation
{
    public Rect Bounds { get; } = bounds;
    public bool HitTest(Point point) => false;
    public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
    public void Render(ImmediateDrawingContext context)
    {
        if (handoff is { IsHolding: true })
        {
            handoff.End();
            presenter?.ReleasePresentation(handoff);
        }
        drawn?.Invoke(frame, "cpu");
    }
    public void Dispose() { }
}
