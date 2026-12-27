using AegiNext.Application;
using AegiNext.Application.Presets;
using AegiNext.Core.Effects;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Rendering;
using AegiNext.Rendering.Fonts;

namespace AegiNext.Desktop.Tests;

public sealed class EffectDesignerPreviewTests
{
    private static readonly string source = BuiltinEffectScripts.Get("fade-in").Source;

    [Fact]
    public void PreviewCopiesTheDocumentRetainingTimingRangesAndExistingEffects()
    {
        var (project, layer) = Clip();
        var range = project.Subtitles[0].AnimationRanges[0].Id;
        var upstream = ProjectEditingOperations.AddEffectInstances(project, [layer.Id], "Existing", source);
        var context = new AnimationTrackTarget(AnimationProperty.SCALE, TextRangeId: range);
        var target = new EffectDesignerPreviewTarget(upstream, Path.GetTempPath(), [layer.Id], context, layer.Start, null);
        var input = new EffectScriptPreviewInput(BuiltinEffectScripts.Get("letter-bounce").Source, new()) { ProjectTarget = target };
        var preview = target.CreateScene(input, CancellationToken.None);
        var result = Assert.Single(preview.Document.Layers);
        var original = Assert.Single(upstream.Layers[0].Effects);
        Assert.Equal(2, result.Effects.Length);
        Assert.Equal(original, result.Effects[0]);
        Assert.Equal(context, result.Effects[1].TargetContext);
        Assert.Equal(layer.AnimationOffset, result.Effects[1].Start);
        Assert.Equal(layer.AnimationOffset + layer.End - layer.Start, result.Effects[1].End);
        Assert.Equal(upstream.Subtitles, preview.Document.Subtitles);
        Assert.Empty(preview.Document.Subtitles[0].Karaoke);
        Assert.Empty(layer.Effects);
        Assert.False(input.HasSameScene(input with { ProjectTarget = target with { Context = null } }));
        Assert.False(input.HasSameScene(input with { ProjectTarget = target with { Document = upstream with { } } }));
        Assert.True(input.HasSameScene(input with { ProjectTarget = target with { LayerIds = [layer.Id] } }));
    }

    [Fact]
    public void RealSceneRendersAtTheSelectedClipOriginAndInvalidatesOnDocumentChange()
    {
        var (project, layer) = Clip();
        var target = new EffectDesignerPreviewTarget(project, Path.GetTempPath(), [layer.Id], null, layer.Start, null);
        var input = new EffectScriptPreviewInput(source, new()) { ProjectTarget = target };
        using var renderer = new EffectScriptPreviewRenderer();
        var request = new EffectScriptPreviewRequest(Guid.NewGuid(), 1, input, fontCatalog: SystemFontCatalog.Empty);
        var first = renderer.Render(request, MediaTime.Zero, CancellationToken.None);
        var second = renderer.Render(request, new(1, 2), CancellationToken.None);
        Assert.NotEqual(first.Pixels.ToArray(), second.Pixels.ToArray());
        Assert.Equal(1, renderer.CompilationCount);
        var changed = project with { Subtitles = [project.Subtitles[0] with { Text = "Different" }] };
        var next = input with { ProjectTarget = target with { Document = changed } };
        var replacement = renderer.Render(new(request.DraftId, 2, next, fontCatalog: SystemFontCatalog.Empty),
            new(1, 2), CancellationToken.None);
        Assert.NotEqual(second.Pixels.ToArray(), replacement.Pixels.ToArray());
        Assert.Equal(2, renderer.CompilationCount);
    }

    [Fact]
    public async Task ScrubbingUsesTheProjectRationalFrameRate()
    {
        var (project, layer) = Clip();
        var target = new EffectDesignerPreviewTarget(project, Path.GetTempPath(), [layer.Id], null, layer.Start, null);
        var input = new EffectScriptPreviewInput(source, new()) { ProjectTarget = target };
        await using var controller = new EffectScriptPreviewController(_ => { }, () => new EffectScriptPreviewTestRenderer());
        controller.Submit(new(Guid.NewGuid(), 1, input), autoPlay: false, debounce: false);
        controller.Seek(new(1, 2));
        await controller.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new MediaTime(11 * 1001, 24000), controller.Snapshot.Position);
        controller.Seek(new(1));
        Assert.Equal(new MediaTime(23 * 1001, 24000), controller.Snapshot.Position);
    }

    [Fact]
    public void SampleTimingToggleAffectsOnlyTheTemporarySubtitle()
    {
        var normal = EffectPresetPreviewScene.Create(new() { Text = "ABC" }, source, null,
            CancellationToken.None, generateKaraoke: false);
        var timed = EffectPresetPreviewScene.Create(new() { Text = "ABC" }, source, null,
            CancellationToken.None, generateKaraoke: true);
        Assert.Empty(Assert.Single(normal.Document.Subtitles).Karaoke);
        Assert.Equal(3, Assert.Single(timed.Document.Subtitles).Karaoke.Length);
        var input = new EffectScriptPreviewInput(source, new()) { GenerateKaraoke = false };
        Assert.False(input.HasSameScene(input with { GenerateKaraoke = true }));
    }

    [Fact]
    public void VideoBackgroundUsesAnIndependentNavigatorAndCanSeekBack()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "vp8.webm");
        using var video = new EffectDesignerPreviewVideo(path, 0, CancellationToken.None);
        var first = video.Read(MediaTime.Zero, (128, 128), CancellationToken.None);
        var later = video.Read(new(1, 4), (128, 128), CancellationToken.None);
        var again = video.Read(MediaTime.Zero, (128, 128), CancellationToken.None);
        Assert.NotEqual(first.Pixels.ToArray(), later.Pixels.ToArray());
        Assert.Equal(first.Pixels.ToArray(), again.Pixels.ToArray());
    }

    private static (ProjectDocument Project, ProjectLayer Layer) Clip()
    {
        var line = new SubtitleLine
        {
            Text = "Real clip", Start = new(7), End = new(8),
            Style = EffectScriptPreviewSceneBuilder.DefaultStyle(320, 180),
            AnimationRanges = [new(Guid.NewGuid(), 0, 4)]
        };
        var layer = new ProjectLayer
        {
            SubtitleId = line.Id, Start = line.Start, End = line.End, AnimationOffset = new(1, 4)
        };
        return (new ProjectDocument
        {
            Width = 320, Height = 180, FrameRate = new(24000, 1001), Subtitles = [line], Layers = [layer]
        }, layer);
    }
}
