using AegiNext.Core.Projects;
using AegiNext.Desktop.Rendering;
using AegiNext.Media.Preview;

namespace AegiNext.Desktop.Tests.Rendering;

public sealed class PreviewPreparationMemoryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompositingAllocatesOnlyOneOutputBufferAndKeepsEarlierFramesStable(bool fallback)
    {
        using var compositor = new ScenePreviewCompositor();
        var background = new SdrVideoFrame(1, 1, [10, 20, 30, 255]);
        var request = new ScenePreviewRequest(1, 1, new ProjectDocument(), new(1), null, background,
            640, 360, Path.GetTempPath(), false);
        SdrVideoFrame Draw() => fallback ? ScenePreviewCompositor.Fallback(request) : compositor.Compose(request, default);
        var first = Draw();
        var firstPixels = first.Pixels.ToArray();
        request = request with { Background = new(1, 1, [200, 100, 50, 255]) };
        var before = GC.GetAllocatedBytesForCurrentThread();
        var next = Draw();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 2L * next.Pixels.Length, $"Allocated {allocated} bytes for {next.Pixels.Length} output bytes.");
        Assert.Equal(firstPixels, first.Pixels.Span);
        Assert.NotEqual(first.Pixels.Span[4 * (180 * 640 + 320)], next.Pixels.Span[4 * (180 * 640 + 320)]);
    }

    [Fact]
    public void RetainedPixelBudgetIncludesTheCompositingBackgroundAndCountsSharedImagesOnce()
    {
        var catalog = new PreviewFrameCatalog();
        var document = new ProjectDocument();
        using var converter = new ProjectPreviewConverter(() => new(document, Path.GetTempPath()), previewFrames: catalog);
        var background = new SdrVideoFrame(1, 1, [1, 2, 3, 255]);
        var composite = new SdrVideoFrame(1, 1, [4, 5, 6, 255]);
        catalog.Register(composite, background, document);
        Assert.Equal(8, converter.GetRetainedBytes(composite));
        catalog.Register(background, background, document);
        Assert.Equal(4, converter.GetRetainedBytes(background));
    }
}
