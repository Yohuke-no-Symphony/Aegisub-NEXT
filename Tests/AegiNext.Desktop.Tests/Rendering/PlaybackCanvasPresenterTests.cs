using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Rendering;
using AegiNext.Media.Preview;
using SkiaSharp;

namespace AegiNext.Desktop.Tests.Rendering;

public sealed class PlaybackCanvasPresenterTests
{
    [Fact]
    public void PauseReplaysOnlyTheLastSuccessfulSceneInTheCurrentPresentation()
    {
        using var presenter = new PlaybackCanvasPresenter((_, _) => { });
        using var target = new SKBitmap(100, 100, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(target);
        var layer = new ProjectLayer
        {
            Kind = LayerKind.SHAPE, Shape = new(ShapeKind.RECTANGLE, 40, 40),
            Transform = new(20, 20), Fill = new(0, 0, 1), End = new(115, 1000)
        };
        var document = new ProjectDocument { Width = 100, Height = 100, Layers = [layer] };
        var handoff = new PlaybackPauseHandoff();
        target.Erase(SKColors.Red);
        var red = new SdrVideoFrame(target.Width, target.Height, target.Bytes);
        var shown = new PlaybackCanvasFrame(document, new MediaTime(100, 1000), red, Path.GetTempPath(), null, handoff);
        var queued = shown with { Background = new(1, 1, [0, 255, 0, 255]), Time = new(125, 1000) };
        using var lifetime = new CancellationTokenSource();

        Assert.Same(red, Render(shown));
        handoff.Begin();
        lifetime.Cancel();
        Assert.Same(red, Render(queued));
        Assert.Equal(SKColors.Blue, target.GetPixel(35, 35));
        Assert.Equal(SKColors.Red, target.GetPixel(85, 85));
        Assert.Same(red, Render(queued with { Background = null }));
        Assert.Equal(SKColors.Blue, target.GetPixel(35, 35));
        Assert.Null(Render(queued with { Document = document with { Name = "Edited" } }));
        var replacement = new PlaybackPauseHandoff();
        replacement.Begin();
        Assert.Null(Render(queued with { PauseHandoff = replacement }));
        var resumed = new PlaybackPauseHandoff(handoff);
        resumed.Begin();
        Assert.Same(red, Render(queued with { PauseHandoff = resumed }));
        handoff.End();
        Assert.Null(Render(queued));

        SdrVideoFrame? Render(PlaybackCanvasFrame input)
        {
            canvas.Clear(SKColors.Black);
            return presenter.DrawFrame(canvas, null, new(0, 0, 100, 100), byte.MaxValue, input, lifetime.Token);
        }
    }
}
