using AegiNext.Application.EffectDesigns;
using AegiNext.Desktop.EffectDesigner;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class EffectDesignerCanvasUiTests
{
    [AvaloniaFact]
    public async Task AddSimultaneousActionsThenUndoAndReopenWithoutModifyingAnotherWork()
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
            var canvas = window.FindControl<BlockCanvas>("Blocks")!;
            Assert.True(canvas.Bounds.Width > 300);
            void Add(string key)
            {
                UiTestActions.Click(window, window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "Add_" + key));
            }
            Add("rise");
            Assert.True(session.CanRun, session.Status);
            Assert.Contains("offset(0, -20)", session.ValidSource);
            Add("scale");
            Assert.True(session.CanRun, session.Status);
            Assert.Contains("factor(1.25, 1.25)", session.ValidSource);
            Assert.Equal(2, session.Document.Nodes.Walk().Count(n => n.Kind == "group"));
            UiTestActions.Click(window, "Undo");
            Assert.DoesNotContain("factor(", session.ValidSource);
            UiTestActions.Click(window, "Redo");
            Assert.Contains("factor(", session.ValidSource);
            var before = session.Document.Nodes;
            var local = new Point(12, 12);
            var start = canvas.TranslatePoint(local, window)!.Value;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + new Point(35, 29));
            window.MouseUp(start + new Point(35, 29), MouseButton.Left);
            Assert.Equal(before, session.Document.Nodes);
            Assert.True(await window.FlushAsync());
            var saved = await session.Store.LoadAsync(session.Document.WorkId);
            Assert.Equal(session.ValidSource, EffectDesignScript.Export(saved.Nodes));
            Assert.False(session.Dirty);
        }
        finally
        {
            window.Close();
            await window.DisposalCompletion;
        }
    }
}
