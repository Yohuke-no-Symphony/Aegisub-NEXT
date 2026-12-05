using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Media.Preview;
using AegiNext.Rendering.Fonts;
using Avalonia;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;

namespace AegiNext.Desktop.Rendering;

internal sealed class PlaybackCanvasDrawOperation(PlaybackCanvasPresenter presenter, Rect bounds, ProjectDocument? document,
    MediaTime time, SdrVideoFrame? frame, string directory, SystemFontCatalog? fonts, Action<SdrVideoFrame, string>? drawn,
    CancellationToken playbackLifetime = default) : ICustomDrawOperation
{
    public Rect Bounds { get; } = bounds;
    public bool HitTest(Point point) => false;
    public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
    public void Render(ImmediateDrawingContext context) => presenter.Render(context, Bounds, document, time, frame, directory, fonts, drawn, playbackLifetime);
    public void Dispose() { }
}
