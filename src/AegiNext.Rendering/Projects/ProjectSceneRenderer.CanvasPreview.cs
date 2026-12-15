using System.Collections.Immutable;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using SkiaSharp;

namespace AegiNext.Rendering.Projects;

public sealed partial class ProjectSceneRenderer
{
    /// <summary>Layer the video and cache project in linear space for synthesis, and directly draw them onto the specified Skia canvas. The resources in window GPU are limited by the current drawing lease.</summary>
    public void DrawCanvasPreview(ProjectDocument document, MediaTime time, SKImage background, int outputWidth,
        int outputHeight, SKCanvas canvas, SKRect destination, GRContext? targetGraphics, byte opacity = byte.MaxValue,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(isDisposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(background);
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(outputWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(outputHeight);
        if (outputWidth > 32768 || outputHeight > 32768 || (long)outputWidth * outputHeight > 33177600)
        {
            throw new ArgumentOutOfRangeException(nameof(outputWidth));
        }
        Prepare(document);
        var layers = GetVisiblePreviewLayers(time);
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha(opacity) };
        var sampling = new SKSamplingOptions(SKFilterMode.Linear);
        if (layers.IsEmpty && outputWidth == background.Width && outputHeight == background.Height)
        {
            cancellationToken.ThrowIfCancellationRequested();
            canvas.DrawImage(background, destination, sampling, paint);
            return;
        }

        PreparePreviewOverlay(document, time, layers, outputWidth, outputHeight, cancellationToken);
        using var target = new LinearRenderSurface(new(outputWidth, outputHeight, PREVIEW_REFERENCE_WHITE_NITS), targetGraphics);
        DrawPreviewLayers(target.Canvas, background, document, outputWidth, outputHeight, true);
        using var image = target.Snapshot();
        using var srgb = SKColorSpace.CreateSrgb();
        var info = new SKImageInfo(outputWidth, outputHeight, SKColorType.Bgra8888, SKAlphaType.Opaque, srgb);
        using var display = (targetGraphics is null ? SKSurface.Create(info) : SKSurface.Create(targetGraphics, true, info))
            ?? throw new InvalidOperationException("The SDR presentation surface could not be created.");
        display.Canvas.DrawImage(image, 0, 0);
        using var displayImage = display.Snapshot();
        cancellationToken.ThrowIfCancellationRequested();
        canvas.DrawImage(displayImage, destination, sampling, paint);
    }

    private ImmutableArray<EvaluatedLayer> GetVisiblePreviewLayers(MediaTime time)
    {
        var layers = EvaluatePreview(time);
        if (previewImageFailures.Count > 0)
        {
            var visibleImages = layers.Where(layer => layer.Source.Image is not null).Select(layer => layer.Source.Image!.AssetId).ToHashSet();
            foreach (var id in previewImageFailures.Keys.Where(id => !visibleImages.Contains(id)).ToArray())
            {
                previewImageFailures.Remove(id);
            }
        }
        return layers;
    }
}
