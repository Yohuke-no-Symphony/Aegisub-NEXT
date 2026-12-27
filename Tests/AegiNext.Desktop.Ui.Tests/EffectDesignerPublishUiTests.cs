using AegiNext.Core.Effects;
using AegiNext.Desktop.EffectDesigner;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class EffectDesignerPublishUiTests
{
    [AvaloniaFact]
    public async Task PublishNewIdentityAndKeepPreviousPresetWhenTheDraftIsInvalid()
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
            UiTestActions.Click(window, "PublishDesign");
            Assert.True(await window.FlushAsync().WaitAsync(TimeSpan.FromSeconds(15)), session.Status);
            var preset = Assert.Single(application.EffectLibrary.Snapshot.Effects.Presets);
            Assert.Equal(preset.Id, session.Document.PresetId);
            Assert.NotEqual(original.Script.Id, EffectScriptParser.Parse(preset.Source).Id);
            Assert.Equal("smart-in", EffectScriptParser.Parse(session.ValidSource!).Id);
            var selected = session.Selected!;
            session.ChangeNode(selected with { Text = "scope" });
            Assert.False(session.CanRun);
            Assert.False(UiTestActions.Find<Button>(window, "PublishDesign").IsEnabled);
            Assert.True(await window.FlushAsync());
            Assert.Equal(preset, Assert.Single(application.EffectLibrary.Snapshot.Effects.Presets));
            UiTestActions.Click(window, "Undo");
            session.Edit(session.Document with { Name = "Second" });
            UiTestActions.Click(window, "PublishDesign");
            Assert.True(await window.FlushAsync().WaitAsync(TimeSpan.FromSeconds(15)), session.Status);
            Assert.Equal("Second", Assert.Single(application.EffectLibrary.Snapshot.Effects.Presets).Name);
            Assert.Equal(preset.Id, session.Document.PresetId);
        }
        finally
        {
            window.Close();
            await window.DisposalCompletion;
        }
    }
}
