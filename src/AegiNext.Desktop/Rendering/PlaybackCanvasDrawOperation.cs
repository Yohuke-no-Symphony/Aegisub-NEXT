using AegiNext.Media.Preview;
using Avalonia;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;

namespace AegiNext.Desktop.Rendering;

internal sealed class PlaybackCanvasDrawOperation(PlaybackCanvasPresenter presenter, Rect bounds, PlaybackCanvasFrame frame,
    Action<SdrVideoFrame, string>? drawn = null,
    CancellationToken playbackLifetime = default) : ICustomDrawOperation
{
    public Rect Bounds { get; } = bounds;
    public bool HitTest(Point point) => false;
    public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
    public void Render(ImmediateDrawingContext context) => presenter.Render(context, Bounds, frame, drawn, playbackLifetime);
    public void Dispose() { }
}
