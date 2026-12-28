using AegiNext.Application.EffectDesigns;
using AegiNext.Desktop.EffectDesigner;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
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
            var original = Assert.Single(application.EffectLibrary.Snapshot.Blocks);
            Assert.Equal("Lift", original.Name);
            Assert.Single(original.Ports);
            Assert.True(session.CanRun, session.Status);
            var instance = session.Selected!;
            Assert.Equal(original.Name, instance.Text);
            Assert.Equal(original.Color, instance.Color);
            UiTestActions.Click(window, "Add_segment");
            UiTestActions.Click(window, window.GetVisualDescendants().OfType<Button>()
                .Single(b => b.Content is "Lift"));
            Assert.True(session.CanRun, session.Status);
            var inserted = session.Selected!;
            Assert.Equal(original.Name, inserted.Text);
            Assert.NotEqual(instance.Id, inserted.Id);
            Assert.NotEqual(instance.Children[1].Id, inserted.Children[1].Id);
            Assert.Equal(inserted.Children[1].Id, Assert.Single(inserted.Ports).NodeId);
            UiTestActions.Click(window, "Undo");
            Assert.Single(session.Document.Nodes.Walk(), n => n.Kind == "group" && n.Text == original.Name);
            Assert.Equal(original.Id, Assert.Single(application.EffectLibrary.Snapshot.Blocks).Id);

            var segment = session.Document.Nodes.Walk().Last(n => n.Kind == "segment");
            var canvas = window.Editor.FindControl<BlockCanvas>("Blocks")!;
            var tile = window.GetVisualDescendants().OfType<Button>().Single(b =>
                b.Content is "Lift");
            tile.BringIntoView();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var start = tile.TranslatePoint(new Point(18, 15), window)!.Value;
            var end = canvas.TranslatePoint(canvas.InsertionBounds(new(segment.Id, false, 0)).Center, window)!.Value;
            window.MouseMove(start);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(original.Name, session.Selected!.Text);
            Assert.Equal(segment.Id, session.Document.Nodes.Locate(session.Selected.Id)!.Value.Parent);
            Assert.Single(application.EffectLibrary.Snapshot.Blocks);
            Assert.True(session.CanRun, session.Status);

            UiTestActions.Click(window, "WrapBlocks");
            var copy = Assert.Single(window.OwnedWindows);
            var name = UiTestActions.Find<TextBox>(copy, "DefinitionName");
            Assert.Equal("Lift 2", name.Text);
            name.Text = "Lift";
            UiTestActions.Click(copy, "ConfirmBlock");
            Assert.True(await window.FlushAsync(), session.Status);
            var saved = application.EffectLibrary.Snapshot.Blocks;
            Assert.Equal(original.Id, Assert.Single(saved, b => b.Name == "Lift").Id);
            Assert.NotEqual(original.Id, Assert.Single(saved, b => b.Name == "Lift 2").Id);
            Assert.Equal("Lift 2", session.Selected!.Text);
        }
        finally
        {
            window.Close();
            await window.DisposalCompletion;
        }
    }

    [AvaloniaFact]
    public async Task LibraryChangesRefreshPaletteAndInsertedInputsStayEditableAfterRemoval()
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
            var action = BlockPalette.Create("rise", session.Document.Nodes);
            var endpoint = action.Children[1];
            var port = new BlockPort
            {
                Name = "Rise Y",
                NodeId = endpoint.Id,
                Index = EffectDesignScript.GetExpressions(endpoint.Text).Length - 1,
                DefaultValue = "-20"
            };
            var block = new EffectBlock { Name = "Lift", Nodes = action.Children, Ports = [port] };
            await application.RunEffectOperationAsync(() => application.EffectLibrary.UpdateBlocksAsync(items => items.Add(block)));
            Dispatcher.UIThread.RunJobs();
            UiTestActions.Click(window, Assert.Single(window.GetVisualDescendants().OfType<Button>(), b => b.Content is "Lift"));
            var inserted = session.Selected!;
            Assert.Equal("Lift", inserted.Text);

            await application.RunEffectOperationAsync(() => application.EffectLibrary.UpdateBlocksAsync(items =>
                items.RemoveAll(item => item.Id == block.Id)));
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), b => b.Content is "Lift");
            Assert.Equal(inserted.Id, session.Selected!.Id);
            var input = window.GetVisualDescendants().OfType<TextBox>().Single(box => AutomationProperties.GetName(box) == port.Name);
            Assert.Equal("-20", input.Text);
            Assert.True(input.Focus());
            input.SelectAll();
            window.KeyTextInput("-42");
            var row = Assert.IsType<Grid>(input.Parent);
            UiTestActions.Click(window, Assert.Single(row.Children.OfType<Button>()));
            Assert.True(await window.FlushAsync(), session.Status);
            Assert.Contains("offset(0, -42)", session.ValidSource);
            var saved = Assert.Single(application.EffectLibrary.Snapshot.Effects.Presets, p => p.Id == session.Document.WorkId);
            Assert.Contains("offset(0, -42)", saved.Source);
            Assert.Empty(application.EffectLibrary.Snapshot.Blocks);

            UiTestActions.Click(window, "Undo");
            Assert.Contains("offset(0, -20)", session.ValidSource);
        }
        finally
        {
            window.Close();
            await window.DisposalCompletion;
        }
    }
}
