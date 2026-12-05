using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Media.Preview;
using AegiNext.Rendering.Fonts;
using AegiNext.Rendering.Projects;

namespace AegiNext.Desktop.Rendering;

internal static class SubtitleStylePreviewRenderer
{
    private const int OUTPUT_WIDTH = 640;
    private const int OUTPUT_HEIGHT = 360;
    private const int THUMBNAIL_WIDTH = 384;
    private const int THUMBNAIL_HEIGHT = 96;
    private const double SAMPLE_FONT_SIZE = 44;
    private static readonly byte[] background = CreateBackground(OUTPUT_WIDTH, OUTPUT_HEIGHT, 64, 64, 64);
    private static readonly byte[] thumbnailBackground = CreateBackground(THUMBNAIL_WIDTH, THUMBNAIL_HEIGHT, 24, 28, 35);

    internal static SdrVideoFrame Render(SubtitleStylePreviewRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scene = SubtitleStylePreviewScene.Create(request.Preset, request.CanvasWidth, request.CanvasHeight, request.Text);
        using var renderer = new ProjectSceneRenderer(scene.Assets, request.FontCatalog);
        var pixels = renderer.ComposePreview(scene.Document, MediaTime.Zero, background,
            OUTPUT_WIDTH, OUTPUT_HEIGHT, OUTPUT_WIDTH * 4, OUTPUT_WIDTH, OUTPUT_HEIGHT, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return new(OUTPUT_WIDTH, OUTPUT_HEIGHT, pixels);
    }

    internal static SdrVideoFrame RenderThumbnail(SubtitleStyle style, string text, SystemFontCatalog? fonts,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var visibleShadowOffset = style.ShadowColor.Alpha > 0 ? style.ShadowOffset : default;
        var shadowExtent = Math.Max(style.ShadowBlur, Math.Max(Math.Abs(visibleShadowOffset.X), Math.Abs(visibleShadowOffset.Y)));
        var paintExtent = Math.Max(shadowExtent, Math.Max(style.FillBlur, Math.Max(style.StrokeBlur, style.StrokeWidth)));
        var dimension = Math.Max(style.FontSize, Math.Max(paintExtent, Math.Abs(style.LetterSpacing)));
        var normalization = SAMPLE_FONT_SIZE / dimension;
        var sample = SubtitleStyleScaling.ScaleDimensions(style with { ShadowOffset = visibleShadowOffset }, normalization) with
        {
            Alignment = TextAlignment.MIDDLE_CENTER,
            TextAlign = null,
            Position = null,
            Margins = new(0, 0, 0),
            Scaling = new() { ReferenceWidth = THUMBNAIL_WIDTH, ReferenceHeight = THUMBNAIL_HEIGHT },
            WrapMode = SubtitleWrapMode.NO_WRAP,
            FontSize = Math.Max(0.01, style.FontSize * normalization)
        };
        var scene = SubtitleStylePreviewScene.Create(sample, THUMBNAIL_WIDTH, THUMBNAIL_HEIGHT, text);
        using var renderer = new ProjectSceneRenderer(scene.Assets, fonts ?? SystemFontCatalog.Empty);
        var ink = renderer.MeasureSubtitlePlacement(scene.Document, scene.Document.Subtitles[0]).Bounds;
        var stroke = sample.Stroke.Alpha > 0 && sample.StrokeWidth > 0 ? sample.StrokeWidth + sample.StrokeBlur * 3 : 0;
        var blur = Math.Max(stroke, sample.FillBlur * 3);
        var shadowPadding = sample.ShadowColor.Alpha > 0 ? sample.ShadowBlur * 3 : 0;
        var paddingX = Math.Max(blur, shadowPadding + Math.Abs(sample.ShadowOffset.X));
        var paddingY = Math.Max(blur, shadowPadding + Math.Abs(sample.ShadowOffset.Y));
        var scale = Math.Min(1, Math.Min((THUMBNAIL_WIDTH - 24) / (ink.Width + 2 * paddingX),
            (THUMBNAIL_HEIGHT - 16) / (ink.Height + 2 * paddingY)));
        if (scale < 1)
        {
            sample = SubtitleStyleScaling.ScaleDimensions(sample, scale) with { FontSize = Math.Max(0.01, sample.FontSize * scale) };
            scene = SubtitleStylePreviewScene.Create(sample, THUMBNAIL_WIDTH, THUMBNAIL_HEIGHT, text);
        }

        var pixels = renderer.ComposePreview(scene.Document, MediaTime.Zero, thumbnailBackground,
            THUMBNAIL_WIDTH, THUMBNAIL_HEIGHT, THUMBNAIL_WIDTH * 4, THUMBNAIL_WIDTH, THUMBNAIL_HEIGHT, cancellationToken);
        return new(THUMBNAIL_WIDTH, THUMBNAIL_HEIGHT, pixels);
    }

    private static byte[] CreateBackground(int width, int height, byte red, byte green, byte blue)
    {
        var pixels = new byte[width * height * 4];
        for (var index = 0; index < pixels.Length; index += 4)
        {
            pixels[index] = blue;
            pixels[index + 1] = green;
            pixels[index + 2] = red;
            pixels[index + 3] = byte.MaxValue;
        }
        return pixels;
    }
}
