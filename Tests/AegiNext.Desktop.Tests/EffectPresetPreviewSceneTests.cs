using AegiNext.Core.Effects;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Rendering;

namespace AegiNext.Desktop.Tests;

/// <summary>Verify the isolation requirements, styling guidelines, and actual script prerequisites of the unified examples.</summary>
public sealed class EffectPresetPreviewSceneTests
{
    /// <summary>In the default scenario, conventional text, one-second duration, and independent logical styles are used as references.</summary>
    [Fact]
    public void DefaultSceneFreezesTheStandardExampleAndSamplesItsMidpoint()
    {
        var options = new EffectPresetPreviewOptions();
        var scene = EffectPresetPreviewScene.Create(options, BuiltinEffectScripts.Get("fade-in").Source, CancellationToken.None);
        var subtitle = Assert.Single(scene.Document.Subtitles);
        var layer = Assert.Single(scene.Document.Layers);

        Assert.Equal("YOSYMPH666", subtitle.Text);
        Assert.Equal(new MediaTime(1), subtitle.End);
        Assert.Equal(new MediaTime(1, 2), options.PosterTime);
        Assert.Equal(320, scene.Document.Width);
        Assert.Equal(180, scene.Document.Height);
        Assert.Equal("sans-serif", subtitle.Style.FontFamily);
        Assert.Equal(32, subtitle.Style.FontSize);
        Assert.Equal(TextAlignment.MIDDLE_CENTER, subtitle.Style.Alignment);
        Assert.Equal(new SubtitleMargins(16, 16, 16), subtitle.Style.Margins);
        Assert.Equal(320, subtitle.Style.Scaling.ReferenceWidth);
        Assert.Equal(180, subtitle.Style.Scaling.ReferenceHeight);
        Assert.Equal(subtitle.Id, layer.SubtitleId);
        Assert.Equal(subtitle.End, layer.End);
        Assert.Null(layer.MotionPath);
        Assert.Null(layer.Mask);
        Assert.Empty(layer.Tracks);
        Assert.Single(layer.Effects);
        Assert.Equal(0xFF404040u, options.BackgroundBgra);
        Assert.Equal(24, options.FramesPerSecond);
        Assert.Equal(32L * 1024 * 1024, options.StaticCacheBytes);
    }

    /// <summary>New duration and canvas-derived static sampling points are created, while each compilation maintains its independent project identity.</summary>
    [Fact]
    public void CustomizedScenesRemainIndependentAndDeriveTheirPosterTime()
    {
        var options = new EffectPresetPreviewOptions
        {
            Duration = new(5),
            CanvasWidth = 640,
            CanvasHeight = 360,
            FontFamily = "Example font",
            FontSize = 48,
            Margin = 24
        };
        var source = BuiltinEffectScripts.Get("fade-in").Source;
        var first = EffectPresetPreviewScene.Create(options, source, CancellationToken.None);
        var second = EffectPresetPreviewScene.Create(options, source, CancellationToken.None);

        Assert.Equal(new MediaTime(5, 2), options.PosterTime);
        Assert.NotEqual(first.Document.Layers[0].Id, second.Document.Layers[0].Id);
        Assert.NotEqual(first.Document.Subtitles[0].Id, second.Document.Subtitles[0].Id);
        Assert.Equal(640, first.Document.Subtitles[0].Style.Scaling.ReferenceWidth);
        Assert.Equal(360, first.Document.Subtitles[0].Style.Scaling.ReferenceHeight);
        Assert.Equal("Example font", first.Document.Subtitles[0].Style.FontFamily);
        Assert.Equal(new MediaTime(5), first.Document.Layers[0].End);
    }

    /// <summary>The complete project is generated using the same business application pipeline for both sentence-level and word-level built-in scripts.</summary>
    [Theory]
    [InlineData("fade-in")]
    [InlineData("fade-out")]
    [InlineData("fade-in-out")]
    [InlineData("pop-in")]
    [InlineData("pop-out")]
    [InlineData("slide-in")]
    [InlineData("slide-out")]
    [InlineData("letter-bounce")]
    [InlineData("letter-pulse")]
    public void BuiltinEffectsCompileTheirCompleteLayerAndSubtitleResults(string id)
    {
        var scene = EffectPresetPreviewScene.Create(new(), BuiltinEffectScripts.Get(id).Source, CancellationToken.None);
        ProjectValidator.Validate(scene.Document);

        Assert.Empty(scene.Document.Layers[0].Tracks);
        var instance = Assert.Single(scene.Document.Layers[0].Effects);
        if (id.StartsWith("letter-", StringComparison.Ordinal))
        {
            var plan = EffectScriptCompiler.CompileInstance(EffectScriptParser.Parse(instance.Source), instance,
                scene.Document.Layers[0], scene.Document.Subtitles[0]);
            Assert.Equal(10, plan.Ranges.Length);
            Assert.Empty(scene.Document.Subtitles[0].AnimationRanges);
        }
    }

    /// <summary>In examples where geometry, range, or duration information is missing, the actual diagnostic details remain intact. No dependencies are generated as replacements.</summary>
    [Theory]
    [InlineData(EffectPresetPreviewTestSources.MASK, "mask")]
    [InlineData(EffectPresetPreviewTestSources.RANGE, "whole graphemes")]
    [InlineData(EffectPresetPreviewTestSources.LONG, "duration")]
    public void UnsatisfiedSampleRequirementsReportTheBusinessFailure(string source, string message)
    {
        var error = Record.Exception(() => EffectPresetPreviewScene.Create(new(), source, CancellationToken.None));

        Assert.NotNull(error);
        Assert.True(error is EffectScriptException or InvalidDataException, error.GetType().FullName);
        Assert.Contains(message, error.Message, StringComparison.Ordinal);
    }

    /// <summary>Failed to prepend the path with the semantic type and script position. This does not depend on the current interface language.</summary>
    [Fact]
    public void MissingMotionPathReportsATypedLocalizableRequirement()
    {
        var error = Assert.Throws<EffectPresetPreviewRequirementException>(() =>
            EffectPresetPreviewScene.Create(new(), EffectPresetPreviewTestSources.PATH, CancellationToken.None));

        Assert.Equal(EffectPresetPreviewRequirement.MOTION_PATH, error.Requirement);
        Assert.Equal(5, error.Line);
        Assert.True(error.Column > 0);
    }

    /// <summary>Canceled requests are not parsed or generate new scenarios.</summary>
    [Fact]
    public void CancelledSampleCreationDoesNotCompile()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => EffectPresetPreviewScene.Create(new(), "invalid source", cancellation.Token));
    }
}
