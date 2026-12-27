using AegiNext.Application.EffectDesigns;
using AegiNext.Desktop.EffectDesigner;
using AegiNext.Desktop.EffectLibrary;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Startup;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class EffectDesignerLifecycleUiTests
{
    [AvaloniaFact]
    public async Task WelcomeOpensOneIndependentDesignerAndSavesBeforeShutdown()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var application = StyleExchangeUiTestFonts.CreateContext(environment.DirectoryPath);
        var shutdown = new TaskCompletionSource();
        await using var coordinator = new DesktopStartupCoordinator(_ => { }, () => shutdown.TrySetResult(), application,
            sessionFactory: (_, _) => throw new InvalidOperationException("Opening a designer must not create a project."));
        coordinator.Start();
        await coordinator.StartupCompletion;
        var welcome = coordinator.WelcomeWindow;
        UiTestActions.Click(welcome, "WelcomeEffectDesignerButton");
        await welcome.ViewModel.EffectDesignerCommand.ExecutionTask!;
        var designer = Assert.Single(welcome.OwnedWindows.OfType<EffectDesignerWindow>());
        Assert.True(designer.IsVisible);
        Assert.True(welcome.IsEffectivelyEnabled);
        Assert.Null(coordinator.MainWindow);
        await welcome.ViewModel.EffectDesignerCommand.ExecuteAsync(null);
        Assert.Same(designer, Assert.Single(welcome.OwnedWindows.OfType<EffectDesignerWindow>()));
        var draft = designer.Session.Document with { Name = "Draft before exit" };
        designer.Session.Edit(draft);

        welcome.Close();
        await shutdown.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(designer.IsVisible);
        Assert.True(designer.DisposalCompletion.IsCompletedSuccessfully);
        Assert.Equal(draft.Name, (await designer.Session.Store.LoadAsync(draft.WorkId)).Name);
    }

    [AvaloniaFact]
    public async Task WorkbenchUndoIsIsolatedAndFailedSavePreventsProjectReplacement()
    {
        await using var context = new MainWindowTestContext();
        await context.OpenMediaAsync();
        await UiTestActions.CreateSubtitleAsync(context);
        var snapshot = context.Session.Editor.Snapshot;
        Assert.True(context.Session.Editor.CanUndo);
        await context.ViewModel.ExecuteCommandAsync(WorkbenchCommand.OPEN_EFFECT_DESIGNER);
        var designer = Assert.Single(context.Window.OwnedWindows.OfType<EffectDesignerWindow>());
        Assert.Contains(designer, context.WindowRegistry.Windows);
        UiTestActions.Press(designer, Key.Z,
            OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control);
        Assert.Same(snapshot, context.Session.Editor.Snapshot);

        var draft = designer.Session.Document with { Name = "Keep this draft" };
        var blocked = Directory.CreateDirectory(Path.Combine(designer.Session.Store.DirectoryPath,
            $"work-{draft.WorkId:N}.json"));
        designer.Session.Edit(draft);
        var close = Assert.IsType<Func<Task<bool>>>(context.Session.PrepareProjectReplacementAsync);
        Assert.False(await close());
        Assert.True(designer.IsVisible);
        Assert.True(designer.Session.Dirty);
        Assert.Equal(draft.Name, designer.Session.Document.Name);
        blocked.Delete();
        Assert.True(await close());
        Assert.DoesNotContain(designer, context.WindowRegistry.Windows);
        Assert.Equal(draft.Name, (await designer.Session.Store.LoadAsync(draft.WorkId)).Name);
        Assert.Same(snapshot, context.Session.Editor.Snapshot);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CopyingAScriptKeepsItsPresetAndTheCurrentProjectIndependent(bool builtIn)
    {
        await using var context = new MainWindowTestContext();
        var snapshot = context.Session.Editor.Snapshot;
        await context.Session.ApplicationContext.Initialization;
        await context.Session.EffectScripts.Completion;
        await context.ViewModel.ExecuteCommandAsync(WorkbenchCommand.OPEN_EFFECT_SCRIPT_LIBRARY);
        var library = Assert.Single(context.Window.OwnedWindows.OfType<EffectLibraryWindow>());
        var effects = library.ViewModel.Effects;
        Assert.True(await effects.SelectBuiltInPageAsync(builtIn));
        if (!builtIn)
        {
            await UiTestActions.AddLibraryEntryAsync(library, "AddEffectScriptButton", "My script");
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(effects.CopyToDesignerCommand.CanExecute(null),
            $"HasDraft={effects.HasDraft}, Busy={effects.IsBusy}, Selection={effects.SelectedIds.Length}, Hook={effects.CopyToDesignerAsync is not null}");
        var preset = effects.Draft!;
        var source = effects.Source;
        var name = effects.Name;
        UiTestActions.Click(library, "CopyToEffectDesignerButton");
        await effects.CopyToDesignerCommand.ExecutionTask!;
        var designer = Assert.Single(context.Window.OwnedWindows.OfType<EffectDesignerWindow>());
        Assert.Equal(name, designer.Session.Document.Name);
        Assert.Equal(EffectDesignScript.Export(EffectDesignScript.Import(source)), designer.Session.ValidSource);
        Assert.Null(designer.Session.Document.PresetId);
        Assert.NotEqual(preset.Id, designer.Session.Document.WorkId);
        designer.Session.Edit(designer.Session.Document with { Name = "Changed copy" });
        Assert.True(await designer.FlushAsync());
        Assert.Equal(preset, effects.Draft);
        Assert.Equal(source, effects.Source);
        Assert.Equal(name, effects.Name);
        Assert.Same(snapshot, context.Session.Editor.Snapshot);
    }
}
