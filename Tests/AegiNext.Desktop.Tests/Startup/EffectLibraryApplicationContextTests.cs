using AegiNext.Application.Presets;
using AegiNext.Core.Presets;
using AegiNext.Desktop.Startup;

namespace AegiNext.Desktop.Tests.Startup;

[Collection("Workspace session")]
public sealed class EffectLibraryApplicationContextTests
{
    [Fact]
    public async Task SharedLibraryResourcesAreSeparateFromSettingsAndCoveredByInitialization()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        await using var context = new DesktopApplicationContext(new(directory.Path));
        await context.Initialization;

        var styles = context.GetLibraryResource(PersonalLibraryKind.STYLE);
        var effects = context.GetLibraryResource(PersonalLibraryKind.EFFECT);
        Assert.Equal(styles, effects);
        Assert.DoesNotContain(styles, context.SettingsResources);
        Assert.Contains(styles, context.InitializationResources);
        Assert.Contains(styles, context.EffectLibraryResources);
    }

    [Fact]
    public async Task MixedCommitPublishesBothLibrariesBeforeEitherNotification()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        await using var context = new DesktopApplicationContext(new(directory.Path));
        await context.Initialization;
        var style = new SubtitleStylePreset(Guid.NewGuid(), "Shared", new());
        var effect = new EffectScriptPreset(Guid.NewGuid(), "Shared effect",
            AegiNext.Core.Effects.BuiltinEffectScripts.Get("fade-in").Source.Replace("\"fade-in\"", "\"shared-effect\"", StringComparison.Ordinal));
        var notifications = 0;
        context.StylesChanged += Observe;
        context.EffectsChanged += Observe;

        await context.RunEffectLibraryOperationAsync(() => context.EffectLibrary.UpdateAsync(
            context.EffectLibrary.Snapshot.Revision, snapshot => snapshot with
            {
                Styles = snapshot.Styles with { Presets = [style] },
                Effects = snapshot.Effects with { Presets = [effect] }
            }));

        Assert.Equal(2, notifications);
        Assert.False(context.StylesBusy);
        Assert.False(context.EffectsBusy);

        void Observe(object? sender, EventArgs e)
        {
            Assert.Equal(style, Assert.Single(context.StyleLibrary.Snapshot.Presets));
            Assert.Equal(effect, Assert.Single(context.EffectScriptLibrary.Snapshot.Presets));
            notifications++;
        }
    }

    [Fact]
    public async Task ConflictingStyleOperationPublishesScriptRefreshedFromAnotherRepository()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        await using var context = new DesktopApplicationContext(new(directory.Path));
        await context.Initialization;
        using var external = new EffectLibraryRepository(context.LibraryPaths.EffectLibraryDirectory,
            context.LibraryPaths.FontsDirectory);
        var expected = context.EffectLibrary.Snapshot.Revision;
        var effect = new EffectScriptPreset(Guid.NewGuid(), "External effect",
            AegiNext.Core.Effects.BuiltinEffectScripts.Get("fade-in").Source.Replace("\"fade-in\"", "\"external-effect\"", StringComparison.Ordinal));
        await external.UpdateEffectsAsync(effects => effects with { Presets = [effect] });
        var notifications = 0;
        context.EffectsChanged += (_, _) => notifications++;

        await Assert.ThrowsAsync<InvalidOperationException>(() => context.RunStyleOperationAsync(() =>
            context.EffectLibrary.UpdateAsync(expected, snapshot => snapshot)));

        Assert.Equal(effect, Assert.Single(context.EffectScriptLibrary.Snapshot.Presets));
        Assert.Equal(1, notifications);
        Assert.False(context.StylesBusy);
        Assert.False(context.EffectsBusy);
    }

    [Fact]
    public async Task CorruptEffectLibraryDoesNotPreventSettingsExport()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var library = Path.Combine(directory.Path, "effect-library");
        Directory.CreateDirectory(library);
        await File.WriteAllTextAsync(Path.Combine(library, "manifest.json"), "{broken");
        await using var context = new DesktopApplicationContext(new(directory.Path));
        await context.Initialization;

        Assert.NotNull(context.EffectLibraryLoadError);
        Assert.Null(context.SettingsLoadError);
        var output = Path.Combine(directory.Path, "settings.aegisettings");
        await context.Tasks.Submit(new AegiNext.Desktop.Settings.Transfer.UserSettingsExportTask(context, new(), output)).Completion;
        Assert.True(File.Exists(output));
    }
}
