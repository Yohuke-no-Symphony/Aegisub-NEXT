using AegiNext.Application.EffectDesigns;
using AegiNext.Desktop.EffectDesigner;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class EffectDesignerLibraryUiTests
{
    [AvaloniaFact]
    public async Task SaveAnActionThenReuseItAndUndoOnlyTheInsertion()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var application = StyleExchangeUiTestFonts.CreateContext(environment.DirectoryPath);
        await application.Initialization;
        var window = new EffectDesignerWindow(application, null);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            UiTestActions.Click(window, "Add_rise");
            UiTestActions.Click(window, "WrapBlocks");
            var form = Assert.Single(window.OwnedWindows);
            UiTestActions.Find<TextBox>(form, "DefinitionName").Text = "Lift";
            var expose = form.GetVisualDescendants().OfType<CheckBox>().Last();
            expose.IsChecked = true;
            UiTestActions.Click(form, "ConfirmBlock");
            Assert.False(form.IsVisible);
            Assert.True(await window.FlushAsync(), window.Session.Status);
            var session = window.Session;
            var original = Assert.Single(session.Document.Versions);
            Assert.Equal("Lift", original.Name);
            Assert.Single(original.Ports);
            Assert.True(session.CanRun, session.Status);
            var available = Assert.Single(await session.Store.ListVersionsAsync());
            Assert.Equal(original.VersionId, available.VersionId);
            var instance = session.Selected!;
            Assert.Equal(original.VersionId, instance.VersionId);
            var selectedId = instance.Id;
            UiTestActions.Click(window, "Add_segment");
            UiTestActions.Click(window, window.GetVisualDescendants().OfType<Button>()
                .Single(b => b.Content is string label && label.StartsWith("Lift · v", StringComparison.Ordinal)));
            Assert.True(session.CanRun, session.Status);
            Assert.Equal(2, session.Document.Nodes.Walk().Count(n => n.VersionId == original.VersionId));
            Assert.NotEqual(selectedId, session.Selected!.Id);
            UiTestActions.Click(window, "Undo");
            Assert.Single(session.Document.Nodes.Walk(), n => n.VersionId == original.VersionId);
            Assert.Single(await session.Store.ListVersionsAsync());
        }
        finally
        {
            window.Close();
            await window.DisposalCompletion;
        }
    }
}
