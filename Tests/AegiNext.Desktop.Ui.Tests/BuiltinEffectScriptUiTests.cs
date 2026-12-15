using AegiNext.Application;
using AegiNext.Core.Editing;
using AegiNext.Core.Effects;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Shortcuts;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using SkiaSharp;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class BuiltinEffectScriptUiTests
{
    [AvaloniaTheory]
    [InlineData(LayerKind.IMAGE)]
    [InlineData(LayerKind.SHAPE)]
    public async Task GraphicSelectionCanApplyFadeUsingTheVisiblePresetControls(LayerKind kind)
    {
        await using var context = new MainWindowTestContext();
        await context.Session.ApplicationContext.Initialization;
        await context.Session.EffectScripts.Completion;
        var asset = new ProjectAsset(Guid.NewGuid(), ProjectAssetKind.IMAGE, "sources/test.png");
        if (kind == LayerKind.IMAGE)
        {
            var path = Path.Combine(context.Session.ProjectDirectory, asset.RelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var bitmap = new SKBitmap(100, 60);
            bitmap.Erase(SKColors.White);
            using var image = SKImage.FromBitmap(bitmap);
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            await File.WriteAllBytesAsync(path, png.ToArray(), TestContext.Current.CancellationToken);
        }
        var layer = new ProjectLayer
        {
            Kind = kind, End = new(4),
            Image = kind == LayerKind.IMAGE ? new(asset.Id, 100, 60) : null,
            Shape = kind == LayerKind.SHAPE ? new(ShapeKind.RECTANGLE, 100, 60) : null
        };
        var document = new ProjectDocument { Assets = kind == LayerKind.IMAGE ? [asset] : [], Layers = [layer] };
        context.Session.Editor.Reset(document);
        context.Session.SelectLayer(layer.Id, [layer.Id]);
        context.Window.GetCommand(WorkbenchCommand.VIEW_EFFECTS).Execute(null);
        UiTestActions.SelectBuiltinPreset(context.Window, "fade-in-out");
        var selector = UiTestActions.Find<ListBox>(context.Window, "EffectPresetList");
        Assert.Contains(context.ViewModel.EffectPresets.Items, item => item.Id == "letter-pulse");
        Assert.Equal(context.ViewModel.EffectPresets.Items.Length, selector.Items.Count);
        Dispatcher.UIThread.RunJobs();

        UiTestActions.Click(context.Window, "ApplyPresetButton");
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(context.ViewModel.EffectPresets.ApplyCommand).ExecutionTask!;

        Assert.Null(context.Session.LastError);
        Assert.Single(context.Session.DocumentSnapshot.Layers[0].Effects);
        Assert.Empty(context.Session.DocumentSnapshot.Layers[0].Tracks);
        Assert.Equal(0, Assert.Single(SceneEvaluator.Evaluate(context.Session.DocumentSnapshot, new(0))).Opacity);
        Assert.Equal(1, Assert.Single(SceneEvaluator.Evaluate(context.Session.DocumentSnapshot, new(2))).Opacity);
        Assert.True(context.Session.Editor.Undo());
        Assert.Same(document, context.Session.DocumentSnapshot);
        Assert.False(context.Session.Editor.CanUndo);
    }

    public static TheoryData<string> BuiltinIds => new(BuiltinEffectScripts.Templates.Select(template => template.Script.Id));

    [AvaloniaTheory]
    [MemberData(nameof(BuiltinIds))]
    public async Task PresetSelectorAppliesTheEmbeddedScriptWithOneUndo(string id)
    {
        await using var context = new MainWindowTestContext();
        await context.OpenMediaAsync();
        var cueId = context.Session.Editor.AddSubtitle(new(1), new(7, 5), "脚本字幕");
        var karaoke = id.StartsWith("karaoke-", StringComparison.Ordinal);
        if (karaoke)
        {
            context.Session.Editor.CreateKaraokeClip(cueId, 0, 2, new(0), new(1, 4));
            context.Session.Editor.CreateKaraokeClip(cueId, 2, 2, new(1, 4), new(2, 5));
        }
        context.Session.SelectCue(cueId);
        Assert.Equal(cueId, context.Session.SelectedCueId);
        context.Window.GetCommand(WorkbenchCommand.VIEW_EFFECTS).Execute(null);
        var before = context.Session.DocumentSnapshot;
        var template = BuiltinEffectScripts.Get(id);

        UiTestActions.SelectBuiltinPreset(context.Window, id);
        UiTestActions.Click(context.Window, "ApplyPresetButton");
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(context.ViewModel.EffectPresets.ApplyCommand).ExecutionTask!;

        var actual = Assert.Single(context.Session.DocumentSnapshot.Layers);
        Assert.Equal(cueId, actual.Id);
        Assert.Empty(actual.Tracks);
        Assert.Empty(context.Session.DocumentSnapshot.Subtitles[0].AnimationRanges);
        var instance = Assert.Single(actual.Effects);
        Assert.Equal(context.ViewModel.EffectPresets.Items.Single(item => item.Id == id).Name, instance.Name);
        Assert.DoesNotContain("Settings.Effect_", instance.Name, StringComparison.Ordinal);
        Assert.Equal(template.Source, instance.Source);
        Assert.Equal(before.Layers[0].AnimationOffset, instance.Start);
        Assert.Equal(before.Layers[0].AnimationOffset + before.Layers[0].End - before.Layers[0].Start, instance.End);
        var compiled = EffectScriptCompiler.CompileInstance(template.Script, instance, actual, before.Subtitles[0]);
        Assert.NotEmpty(compiled.Channels);
        if (id.StartsWith("letter-", StringComparison.Ordinal))
        {
            Assert.Equal(4, compiled.Ranges.Length);
        }
        if (karaoke)
        {
            Assert.Equal([2, 2], compiled.Ranges.Select(range => range.Utf16Length));
        }
        var restored = ProjectStore.Deserialize(ProjectStore.Serialize(context.Session.DocumentSnapshot));
        Assert.Equal(instance.Id, Assert.Single(restored.Layers[0].Effects).Id);
        Assert.Equal(instance.Source, restored.Layers[0].Effects[0].Source);
        Assert.Equal(instance.Parameters, restored.Layers[0].Effects[0].Parameters);
        Assert.Equal(before.Subtitles[0].Karaoke.ToArray(), restored.Subtitles[0].Karaoke.ToArray());
        Assert.True(context.Session.Editor.Undo());
        Assert.Same(before, context.Session.DocumentSnapshot);
    }

    [AvaloniaFact]
    public async Task ApplyingFadeInThenFadeOutThroughThePresetSelectorKeepsBothEdgesAndOneUndoPerApplication()
    {
        await using var context = new MainWindowTestContext();
        await context.OpenMediaAsync();
        var cueId = context.Session.Editor.AddSubtitle(new(1), new(5), "组合淡入淡出");
        context.Session.SelectCue(cueId);
        context.Window.GetCommand(WorkbenchCommand.VIEW_EFFECTS).Execute(null);

        UiTestActions.SelectBuiltinPreset(context.Window, "fade-in");
        UiTestActions.Click(context.Window, "ApplyPresetButton");
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(context.ViewModel.EffectPresets.ApplyCommand).ExecutionTask!;
        var entrance = context.Session.DocumentSnapshot;
        Assert.Equal(0.75, Assert.Single(SceneEvaluator.Evaluate(entrance, new(23, 20))).Opacity, 12);
        Assert.Equal(1, Assert.Single(SceneEvaluator.Evaluate(entrance, new(97, 20))).Opacity, 12);

        UiTestActions.SelectBuiltinPreset(context.Window, "fade-out");
        UiTestActions.Click(context.Window, "ApplyPresetButton");
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(context.ViewModel.EffectPresets.ApplyCommand).ExecutionTask!;

        var composed = context.Session.DocumentSnapshot;
        Assert.Equal(0.75, Assert.Single(SceneEvaluator.Evaluate(composed, new(23, 20))).Opacity, 12);
        Assert.Equal(1, Assert.Single(SceneEvaluator.Evaluate(composed, new(3))).Opacity, 12);
        Assert.Equal(0.75, Assert.Single(SceneEvaluator.Evaluate(composed, new(97, 20))).Opacity, 12);
        Assert.True(context.Session.Editor.Undo());
        Assert.Same(entrance, context.Session.DocumentSnapshot);
        Assert.Equal(0.75, Assert.Single(SceneEvaluator.Evaluate(context.Session.DocumentSnapshot, new(23, 20))).Opacity, 12);
        Assert.Equal(1, Assert.Single(SceneEvaluator.Evaluate(context.Session.DocumentSnapshot, new(97, 20))).Opacity, 12);
        Assert.True(context.Session.Editor.Redo());
        Assert.Same(composed, context.Session.DocumentSnapshot);
    }
}
