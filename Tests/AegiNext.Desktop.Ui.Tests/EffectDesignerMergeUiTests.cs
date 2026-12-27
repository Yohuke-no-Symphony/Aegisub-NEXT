using AegiNext.Application.EffectDesigns;
using AegiNext.Desktop.EffectDesigner;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class EffectDesignerMergeUiTests
{
    [AvaloniaFact]
    public async Task ChooseOneConflictingValueAndUndoTheWholeUpdate()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var application = StyleExchangeUiTestFonts.CreateContext(environment.DirectoryPath);
        await application.Initialization;
        var window = new EffectDesignerWindow(application, null);
        try
        {
            var session = window.Session;
            var work = session.Document;
            var segment = session.Selected!;
            var first = BlockPalette.Create("rise", work.Nodes);
            var original = EffectDesignBlocks.CreateVersion(first, null, "1.0");
            var target = original with
            {
                VersionId = Guid.NewGuid(), Version = "1.1",
                Nodes = [original.Nodes[0], original.Nodes[1] with { Text = "at 1 position offset(0, -25)" }]
            };
            var local = EffectDesignBlocks.Instantiate(original);
            local = local with { Children = [local.Children[0], local.Children[1] with { Text = "at 1 position offset(0, -30)" }] };
            window.OpenDocument(work with
            {
                Nodes = work.Nodes.Update(segment.Id, n => n with { Children = [local] }),
                Versions = [original, target], SelectedId = local.Id
            });
            window.Show();
            Dispatcher.UIThread.RunJobs();
            UiTestActions.Click(window, "CompareBlock");
            var dialog = Assert.Single(window.OwnedWindows);
            var confirm = UiTestActions.Find<Button>(dialog, "ConfirmMerge");
            Assert.False(confirm.IsEnabled);
            var choice = dialog.GetVisualDescendants().OfType<RadioButton>().Single(b => b.Content is TextBlock { Text: "-25" });
            choice.IsChecked = true;
            Assert.True(confirm.IsEnabled);
            UiTestActions.Click(dialog, confirm);
            Assert.True(await window.FlushAsync(), session.Status);
            Assert.Equal(target.VersionId, session.Selected!.VersionId);
            Assert.Contains("-25", session.ValidSource);
            UiTestActions.Click(window, "Undo");
            Assert.Equal(original.VersionId, session.Selected!.VersionId);
            Assert.Contains("-30", session.ValidSource);
        }
        finally
        {
            window.Close();
            await window.DisposalCompletion;
        }
    }
}
