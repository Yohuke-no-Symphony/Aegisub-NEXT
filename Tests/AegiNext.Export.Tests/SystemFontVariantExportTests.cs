using AegiNext.Testing.Media;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Media.Decoding;
using AegiNext.Export;
using AegiNext.Rendering.Fonts;
using AegiNext.Rendering.Projects;
using SkiaSharp;

namespace AegiNext.Export.Tests;

/// <summary>Verify the system naming by using shared layout measurement and independent export of the actual decoded frames from the worker.</summary>
[Collection(nameof(NativeExportTestGroup))]
public sealed class SystemFontVariantExportTests
{
    /// <summary>The metrics of rendered video export for independent and variable fonts, as well as the cache and actual rendered frames, are distinct from the old binary style.</summary>
    [MacNotoVariantExportTheory]
    [InlineData("Noto Sans SC", false)]
    [InlineData("Noto Serif SC", true)]
    [Trait("Category", "SystemFontVariantExport")]
    public async Task WorkerPreservesSemiBoldAndBlackBeyondLegacyBoldFlags(string family, bool variable)
    {
        var catalog = new SystemFontCatalog(SKFontManager.Default, [family]);
        var semiBold = Assert.Single(catalog.Faces, face => face.FamilyName == family && face.Variant.Name == "SemiBold");
        var black = Assert.Single(catalog.Faces, face => face.FamilyName == family && face.Variant.Name == "Black");
        Assert.Equal(variable, semiBold.IsVariable);
        Assert.Equal(variable, black.IsVariable);
        Assert.Equal(600, semiBold.Variant.Weight);
        Assert.Equal(900, black.Variant.Weight);
        if (variable)
        {
            Assert.True(semiBold.NamedInstanceIndex > 0);
            Assert.True(black.NamedInstanceIndex > 0);
            Assert.NotEqual(semiBold.NamedInstanceIndex, black.NamedInstanceIndex);
        }

        using var fixture = await SdrPreviewFixture.CreateAsync(false);
        var directory = Path.GetDirectoryName(fixture.MediaPath)!;
        var first = Project(fixture.MediaPath, semiBold);
        var second = WithStyle(first, first.Subtitles[0].Style with
        {
            FontVariant = black.Variant, Bold = true, Italic = black.Variant.Italic
        });
        var regular = WithStyle(first, first.Subtitles[0].Style with { FontVariant = null, Bold = false });
        var bold = WithStyle(first, first.Subtitles[0].Style with { FontVariant = null, Bold = true });

        using var renderer = new ProjectSceneRenderer(new DirectoryProjectAssetResolver(directory));
        var firstLayout = renderer.MeasureSubtitleTextLayout(first, first.Subtitles[0]);
        var secondLayout = renderer.MeasureSubtitleTextLayout(second, second.Subtitles[0]);
        Assert.True(firstLayout.HasInk);
        Assert.True(secondLayout.HasInk);
        Assert.Equal(first.Subtitles[0].Text.Length, firstLayout.Graphemes.Length);
        Assert.Equal(second.Subtitles[0].Text.Length, secondLayout.Graphemes.Length);
        Assert.All(firstLayout.Runs, run =>
        {
            Assert.Equal(semiBold.Variant, run.Style.FontVariant);
            Assert.Equal(semiBold.Variant, run.ResolvedFontVariant);
            Assert.True(semiBold.Aliases.Contains(run.ResolvedFontFamily, StringComparer.OrdinalIgnoreCase));
        });
        Assert.All(secondLayout.Runs, run =>
        {
            Assert.Equal(black.Variant, run.Style.FontVariant);
            Assert.Equal(black.Variant, run.ResolvedFontVariant);
            Assert.True(black.Aliases.Contains(run.ResolvedFontFamily, StringComparer.OrdinalIgnoreCase));
        });
        Assert.True(firstLayout.Bounds != secondLayout.Bounds || !firstLayout.Graphemes.SequenceEqual(secondLayout.Graphemes),
            "Switching between named weights must change actual glyph bounds or grapheme measurements.");

        var semiBoldPixels = RenderPixels(renderer, first);
        var blackPixels = RenderPixels(renderer, second);
        AssertDifferent(semiBoldPixels, blackPixels, "SemiBold and Black must differ at pixels rendered by both weights.");
        Assert.True(AlphaCoverage(blackPixels) > AlphaCoverage(semiBoldPixels),
            "Black must use heavier glyphs than SemiBold.");
        AssertDifferent(semiBoldPixels, RenderPixels(renderer, regular), "SemiBold must remain distinct from the regular weight.");
        AssertDifferent(blackPixels, RenderPixels(renderer, bold), "Black must remain distinct from the bold weight.");
        var restoredLayout = renderer.MeasureSubtitleTextLayout(first, first.Subtitles[0]);
        Assert.Equal(firstLayout.Bounds, restoredLayout.Bounds);
        Assert.Equal(firstLayout.Graphemes.ToArray(), restoredLayout.Graphemes.ToArray());
        Assert.Equal(semiBoldPixels, RenderPixels(renderer, first));

        var semiBoldFrames = await ExportFramesAsync(first, directory, "semibold.mkv");
        var blackFrames = await ExportFramesAsync(second, directory, "black.mkv");
        var regularFrames = await ExportFramesAsync(regular, directory, "legacy-regular.mkv");
        var boldFrames = await ExportFramesAsync(bold, directory, "legacy-bold.mkv");
        for (var index = 0; index < semiBoldFrames.Count; index++)
        {
            var time = new MediaTime(index, 25);
            Assert.Equal(time, semiBoldFrames[index].Time);
            Assert.Equal(time, blackFrames[index].Time);
            Assert.Equal(time, regularFrames[index].Time);
            Assert.Equal(time, boldFrames[index].Time);
            AssertDifferent(semiBoldFrames[index].Luma, blackFrames[index].Luma,
                "Video frames at matching times must differ between named weights.");
            AssertDifferent(semiBoldFrames[index].Luma, regularFrames[index].Luma,
                "The export worker must preserve SemiBold independently of Bold=false.");
            AssertDifferent(blackFrames[index].Luma, boldFrames[index].Luma,
                "The export worker must preserve Black independently of Bold=true.");
        }

        Assert.Empty(Directory.GetDirectories(directory, ".aeginext-export-*"));
    }

    private static ProjectDocument Project(string mediaPath, SystemFontFace face)
    {
        var asset = new ProjectAsset(Guid.NewGuid(), ProjectAssetKind.MEDIA, string.Empty, ExternalPath: mediaPath);
        var line = new SubtitleLine
        {
            Text = "A你8", End = new(3, 25),
            Style = new()
            {
                FontFamily = face.FamilyName, FontVariant = face.Variant,
                Bold = face.Variant.Weight >= 700, Italic = face.Variant.Italic,
                FontSize = 24, Alignment = TextAlignment.TOP_LEFT, Margins = new(8, 8, 8),
                StrokeWidth = 0, ShadowColor = SceneColor.Transparent, ShadowBlur = 0
            }
        };
        return new()
        {
            Width = SdrPreviewFixture.WIDTH, Height = SdrPreviewFixture.HEIGHT,
            Assets = [asset], Media = new(asset.Id, SdrPreviewFixture.VIDEO_STREAM_INDEX, null, MediaTime.Zero),
            Subtitles = [line],
            Layers = [new()
            {
                Id = line.Id, Kind = LayerKind.SUBTITLE, SubtitleId = line.Id, Start = line.Start, End = line.End
            }]
        };
    }

    private static ProjectDocument WithStyle(ProjectDocument project, SubtitleStyle style)
    {
        return project with { Subtitles = [project.Subtitles[0] with { Style = style }] };
    }

    private static byte[] RenderPixels(ProjectSceneRenderer renderer, ProjectDocument project)
    {
        using var surface = renderer.Render(project, MediaTime.Zero);
        return surface.CopySrgbBgra();
    }

    private static long AlphaCoverage(byte[] pixels)
    {
        var sum = 0L;
        for (var index = 3; index < pixels.Length; index += 4)
        {
            sum += pixels[index];
        }

        return sum;
    }

    private static void AssertDifferent(byte[] first, byte[] second, string reason)
    {
        Assert.Equal(first.Length, second.Length);
        Assert.False(first.AsSpan().SequenceEqual(second), reason);
    }

    private static async Task<IReadOnlyList<(MediaTime Time, byte[] Luma)>> ExportFramesAsync(
        ProjectDocument project, string directory, string fileName)
    {
        var output = Path.Combine(directory, fileName);
        var request = new VideoExportRequest(project, directory, output)
        {
            Codec = VideoCodec.H264, EncodingMode = VideoEncodingMode.SOFTWARE, DecodeMode = VideoDecodeMode.Software,
            AudioMode = AudioExportMode.None, Quality = 0, Preset = "ultrafast",
            WorkerPath = Environment.GetEnvironmentVariable("AEGINEXT_EXPORT_WORKER_PATH"),
            FfmpegPath = Environment.GetEnvironmentVariable("AEGINEXT_FFMPEG_PATH")
        };
        var result = await new VideoExporter().ExportAsync(request);
        Assert.Equal(3UL, result.Frames);
        Assert.Equal("libx264", result.Encoder);
        var frames = new List<(MediaTime Time, byte[] Luma)>();
        using var decoder = FfmpegVideoDecoder.Open(output, 0);
        for (var index = 0; index < 3; index++)
        {
            using var frame = decoder.ReadFrame();
            Assert.NotNull(frame);
            Assert.Equal(project.Width, frame.Info.Width - frame.Info.CropLeft - frame.Info.CropRight);
            Assert.Equal(project.Height, frame.Info.Height - frame.Info.CropTop - frame.Info.CropBottom);
            Assert.Equal(8, frame.Info.ComponentDepths[0]);
            Assert.NotNull(frame.Info.PresentationTimestamp);
            var source = frame.CopyPlane(0);
            var luma = new byte[project.Width * project.Height];
            var rowBytes = frame.GetPlaneInfo(0).RowBytes;
            for (var y = 0; y < project.Height; y++)
            {
                source.AsSpan((y + frame.Info.CropTop) * rowBytes + frame.Info.CropLeft, project.Width)
                    .CopyTo(luma.AsSpan(y * project.Width, project.Width));
            }
            frames.Add((frame.Info.PresentationTimestamp.ToMediaTime(), luma));
        }
        using var unexpected = decoder.ReadFrame();
        Assert.Null(unexpected);
        Assert.Empty(Directory.GetDirectories(directory, ".aeginext-export-*"));
        return frames;
    }
}
