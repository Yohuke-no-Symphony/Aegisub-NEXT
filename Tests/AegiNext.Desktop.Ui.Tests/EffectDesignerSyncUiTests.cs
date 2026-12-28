using AegiNext.Application.EffectDesigns;
using AegiNext.Core.Effects;
using AegiNext.Desktop.EffectDesigner;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class EffectDesignerSyncUiTests
{
    [AvaloniaFact]
    public async Task BothEditorsFollowTheSamePresetWithoutRecreatingDeletedScripts()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var application = StyleExchangeUiTestFonts.CreateContext(environment.DirectoryPath);
        await application.Initialization;
        var window = new EffectDesignerWindow(application, null);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var session = window.Session;
            UiTestActions.Click(window, "Add_rise");
            Assert.True(await window.FlushAsync(), session.Status);
            var preset = Assert.Single(application.EffectLibrary.Snapshot.Effects.Presets);
            var source = "# keep this comment\n" + preset.Source.Replace("-20", "-33", StringComparison.Ordinal);
            await application.RunEffectOperationAsync(() => application.EffectLibrary.UpdateEffectsAsync(
                library => library with { Presets = [preset with { Name = "Changed in library", Source = source }] }));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Changed in library", session.Document.Name);
            Assert.Contains("-33", session.ValidSource);
            session.Edit(session.Document with { Name = "Renamed on canvas" });
            Assert.True(await window.FlushAsync(), session.Status);
            var renamed = Assert.Single(application.EffectLibrary.Snapshot.Effects.Presets);
            Assert.Equal(preset.Id, renamed.Id);
            Assert.Equal(source, renamed.Source);
            var frame = session.Document.Nodes.Walk().First(n => n.Text.Contains("-33", StringComparison.Ordinal));
            session.ChangeNode(frame with { Text = frame.Text.Replace("-33", "-49", StringComparison.Ordinal) });
            Assert.True(await window.FlushAsync(), session.Status);
            var edited = Assert.Single(application.EffectLibrary.Snapshot.Effects.Presets);
            Assert.Equal(source.Replace("-33", "-49", StringComparison.Ordinal), edited.Source);
            await application.RunEffectOperationAsync(() => application.EffectLibrary.UpdateEffectsAsync(
                library => library with { Presets = [] }));
            Dispatcher.UIThread.RunJobs();
            Assert.Null(session.SavedPreset?.Id);
            Assert.True(await window.FlushAsync(), session.Status);
            Assert.Empty(application.EffectLibrary.Snapshot.Effects.Presets);
        }
        finally
        {
            window.Close();
            await window.DisposalCompletion;
        }
    }

    [AvaloniaFact]
    public async Task SavingAnExampleCreatesOnePersonalEffectAndKeepsTheLastValidScript()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var application = StyleExchangeUiTestFonts.CreateContext(environment.DirectoryPath);
        await application.Initialization;
        var original = BuiltinEffectScripts.Get("smart-in");
        var window = new EffectDesignerWindow(application, null, original.Source, "Intro");
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var session = window.Session;
            UiTestActions.Click(window, "SaveWork");
            Assert.True(await window.FlushAsync().WaitAsync(TimeSpan.FromSeconds(15)), session.Status);
            var preset = Assert.Single(application.EffectLibrary.Snapshot.Effects.Presets);
            Assert.Equal(preset.Id, session.SavedPreset?.Id);
            Assert.NotEqual(original.Script.Id, EffectScriptParser.Parse(preset.Source).Id);
            Assert.Equal(preset.Source, session.ValidSource);
            var selected = session.Selected!;
            session.ChangeNode(selected with { Text = "scope" });
            Assert.False(session.CanRun);
            Assert.False(await window.FlushAsync());
            Assert.Equal(preset, Assert.Single(application.EffectLibrary.Snapshot.Effects.Presets));
            UiTestActions.Click(window, "Undo");
            session.Edit(session.Document with { Name = "Second" });
            UiTestActions.Click(window, "SaveWork");
            Assert.True(await window.FlushAsync().WaitAsync(TimeSpan.FromSeconds(15)), session.Status);
            Assert.Equal("Second", Assert.Single(application.EffectLibrary.Snapshot.Effects.Presets).Name);
            Assert.Equal(preset.Id, session.SavedPreset?.Id);
        }
        finally
        {
            window.Close();
            await window.DisposalCompletion;
        }
    }
}
