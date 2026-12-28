using AegiNext.Application.EffectDesigns;
using AegiNext.Desktop.EffectDesigner;
using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.EffectLibrary;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Startup;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class EffectDesignerLifecycleUiTests
{
    [AvaloniaFact]
    public async Task WelcomeLibraryOpensTheVisualEditorWithoutCreatingAProject()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var application = StyleExchangeUiTestFonts.CreateContext(environment.DirectoryPath);
        await using var coordinator = new DesktopStartupCoordinator(_ => { }, () => { }, application,
            sessionFactory: (_, _) => throw new InvalidOperationException("Editing a library script must not create a project."));
        coordinator.Start();
        await coordinator.StartupCompletion;
        var welcome = coordinator.WelcomeWindow;
        UiTestActions.Click(welcome, "WelcomeEffectLibraryButton");
        await welcome.ViewModel.StyleLibraryCommand.ExecutionTask!;
        var library = Assert.Single(welcome.OwnedWindows.OfType<EffectLibraryWindow>());
        library.SelectPage(EffectLibraryPage.EFFECTS);
        await UiTestActions.AddLibraryEntryAsync(library, "AddEffectScriptButton", "Welcome effect");
        UiTestActions.Click(library, "VisualMode");

        var host = UiTestActions.Find<ContentControl>(library, "VisualHost");
        var editor = Assert.IsType<EffectDesignerView>(host.Content);
        Assert.True(editor.IsEffectivelyVisible);
        Assert.Equal("Welcome effect", editor.Session.Document.Name);
        Assert.Null(coordinator.MainWindow);
        Assert.Empty(welcome.OwnedWindows.OfType<EffectDesignerWindow>());
    }

    [AvaloniaFact]
    public async Task WelcomeShortcutOpensOneIndependentDesignerAndSavesBeforeShutdown()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var application = StyleExchangeUiTestFonts.CreateContext(environment.DirectoryPath);
        var shutdown = new TaskCompletionSource();
        await using var coordinator = new DesktopStartupCoordinator(_ => { }, () => shutdown.TrySetResult(), application,
            sessionFactory: (_, _) => throw new InvalidOperationException("Opening a designer must not create a project."));
        coordinator.Start();
        await coordinator.StartupCompletion;
        var welcome = coordinator.WelcomeWindow;
        await application.UpdatePreferencesAsync(current => current with
        {
            ShortcutBindings = [.. current.ShortcutBindings.Select(binding => binding.Command == WorkbenchCommand.OPEN_EFFECT_DESIGNER
                ? binding with { Gesture = "F6" }
                : binding)]
        }, reportError: true);
        UiTestActions.Press(welcome, Key.F6);
        await welcome.ViewModel.EffectDesignerCommand.ExecutionTask!;
        var designer = Assert.Single(welcome.OwnedWindows.OfType<EffectDesignerWindow>());
        Assert.True(designer.IsVisible);
        Assert.True(welcome.IsEffectivelyEnabled);
        Assert.Null(coordinator.MainWindow);
        await welcome.ViewModel.EffectDesignerCommand.ExecuteAsync(null);
        Assert.Same(designer, Assert.Single(welcome.OwnedWindows.OfType<EffectDesignerWindow>()));
        UiTestActions.Click(designer, "Add_rise");
        var draft = designer.Session.Document with { Name = "Draft before exit" };
        designer.Session.Edit(draft);

        welcome.Close();
        await shutdown.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(designer.IsVisible);
        Assert.True(designer.DisposalCompletion.IsCompletedSuccessfully);
        Assert.Equal(draft.Name, Assert.Single(application.EffectLibrary.Snapshot.Effects.Presets).Name);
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

        UiTestActions.Click(designer, "Add_rise");
        var draft = designer.Session.Document with { Name = "Keep this draft" };
        designer.Session.Edit(draft);
        var frame = draft.Nodes.Walk().First(node => node.Kind == "at");
        designer.Session.ChangeNode(frame with { Text = "at invalid" });
        var close = Assert.IsType<Func<Task<bool>>>(context.Session.PrepareProjectReplacementAsync);
        var closing = close();
        var confirm = await UiTestActions.WaitForMessageBoxAsync(designer, closing);
        confirm.Close(new CommonMessageBoxResult(MessageBoxAction.CANCEL));
        Assert.False(await closing);
        Assert.True(designer.IsVisible);
        Assert.True(designer.Session.Dirty);
        Assert.Equal(draft.Name, designer.Session.Document.Name);
        designer.Session.ChangeNode(frame);
        Assert.True(await close());
        Assert.DoesNotContain(designer, context.WindowRegistry.Windows);
        Assert.Equal(draft.Name, Assert.Single(context.Session.EffectScriptLibrary.Snapshot.Presets).Name);
        Assert.Same(snapshot, context.Session.Editor.Snapshot);
    }

    [AvaloniaFact]
    public async Task EditingTheSameLibraryDraftInBothModesSavesOneScriptWithoutOpeningAnotherWindow()
    {
        await using var context = new MainWindowTestContext();
        var snapshot = context.Session.Editor.Snapshot;
        await context.Session.ApplicationContext.Initialization;
        await context.Session.EffectScripts.Completion;
        await context.ViewModel.ExecuteCommandAsync(WorkbenchCommand.OPEN_EFFECT_SCRIPT_LIBRARY);
        var library = Assert.Single(context.Window.OwnedWindows.OfType<EffectLibraryWindow>());
        var effects = library.ViewModel.Effects;
        await UiTestActions.AddLibraryEntryAsync(library, "AddEffectScriptButton", "My script");
        var original = Assert.Single(context.Session.EffectScriptLibrary.Snapshot.Presets);
        effects.PreviewText = "Two editors";
        effects.PreviewDuration.Load(3);
        effects.Source = "# test comment\n" + original.Source.Replace("300ms", "420ms", StringComparison.Ordinal);
        UiTestActions.Click(library, "VisualMode");
        Dispatcher.UIThread.RunJobs();
        var host = UiTestActions.Find<ContentControl>(library, "VisualHost");
        var designer = Assert.IsType<EffectDesignerView>(host.Content);
        Assert.Empty(context.Window.OwnedWindows.OfType<EffectDesignerWindow>());
        Assert.Equal(effects.Name, designer.Session.Document.Name);
        Assert.Equal(original.Id, designer.Session.Document.WorkId);
        var sample = UiTestActions.Find<TextBox>(library, "DesignerPreviewText");
        Assert.Equal("Two editors", sample.Text);
        sample.Text = "Same script";
        var segment = designer.Session.Document.Nodes.Walk().First(node => node.Kind == "segment");
        Assert.Contains("420ms", segment.Text);
        designer.Session.ChangeNode(segment with { Text = "segment enter fixed 550ms" });
        Assert.Contains("550ms", effects.Source);
        designer.Session.ChangeNode(segment with { Text = "segment enter fixed" });
        UiTestActions.Click(library, "ScriptMode");
        Assert.True(effects.IsVisualMode);
        Assert.False(await effects.SavePendingAsync());
        Assert.Equal(original, Assert.Single(context.Session.EffectScriptLibrary.Snapshot.Presets));

        designer.Session.ChangeNode(segment with { Text = "segment enter fixed 600ms" });
        UiTestActions.Click(library, "ScriptMode");
        Dispatcher.UIThread.RunJobs();
        Assert.False(effects.IsVisualMode);
        Assert.Equal("Same script", effects.PreviewText);
        Assert.Equal(3m, effects.PreviewDuration.Value);
        var input = UiTestActions.Find<TextBox>(library, "ScriptTextInput");
        Assert.Contains("600ms", input.Text);
        input.Text = effects.Source.Replace("600ms", "710ms", StringComparison.Ordinal);
        UiTestActions.Click(library, "VisualMode");
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("710ms", Assert.IsType<EffectDesignerView>(host.Content).Session.ValidSource);
        UiTestActions.Click(library, "SaveEffectScriptButton");
        await effects.SelectionCompletion;
        var saved = Assert.Single(context.Session.EffectScriptLibrary.Snapshot.Presets);
        Assert.Equal(original.Id, saved.Id);
        Assert.Equal(effects.Source, saved.Source);
        Assert.Contains("710ms", saved.Source);
        Assert.StartsWith("# test comment", saved.Source);
        var application = context.Session.ApplicationContext;
        await application.SaveEffectScriptAsync(saved with { Name = "Changed elsewhere" }, saved);
        Dispatcher.UIThread.RunJobs();
        Assert.True(effects.IsVisualMode);
        Assert.Equal("Changed elsewhere", designer.Session.Document.Name);
        Assert.False(effects.IsDirty);
        Assert.Same(snapshot, context.Session.Editor.Snapshot);
    }

    [AvaloniaFact]
    public async Task BuiltinRequiresExplicitCopyBeforeVisualEditing()
    {
        await using var context = new MainWindowTestContext();
        await context.Session.ApplicationContext.Initialization;
        await context.Session.EffectScripts.Completion;
        await context.ViewModel.ExecuteCommandAsync(WorkbenchCommand.OPEN_EFFECT_SCRIPT_LIBRARY);
        var library = Assert.Single(context.Window.OwnedWindows.OfType<EffectLibraryWindow>());
        var effects = library.ViewModel.Effects;
        Assert.True(await effects.SelectBuiltInPageAsync(true));
        var template = effects.Draft!;
        Assert.True(effects.IsReadOnly);
        Assert.Empty(context.Session.EffectScriptLibrary.Snapshot.Presets);
        await UiTestActions.AddLibraryEntryAsync(library, "CopyToPersonalButton", "My copy");
        var copy = Assert.Single(context.Session.EffectScriptLibrary.Snapshot.Presets);
        Assert.Equal("My copy", copy.Name);
        Assert.NotEqual(template.Id, copy.Id);
        Assert.Equal(template, effects.Effects.Single(item => item.Id == template.Id).Preset);
        Assert.Equal(copy.Id, effects.Draft!.Id);
        Assert.True(effects.CanEdit);
        UiTestActions.Click(library, "VisualMode");
        Assert.True(effects.IsVisualMode);
        Assert.False(effects.IsDirty);
    }
}
