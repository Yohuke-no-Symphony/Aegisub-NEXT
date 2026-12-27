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
    public async Task DragFromPaletteToEmptyBranchThenMoveAcrossElseAndUndo()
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
            UiTestActions.Click(window, "Add_if");
            var branchId = session.Selected!.Id;
            EffectDesignNode Branch() => session.Document.Nodes.Walk().Single(n => n.Id == branchId);
            Point At(double x, double y)
            {
                var (zoom, pan, _) = canvas.View;
                return canvas.TranslatePoint(new Point(x * zoom + pan.X, y * zoom + pan.Y), window)!.Value;
            }
            void Drag(Point start, Point end)
            {
                window.MouseMove(start);
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(start + new Point(8, 0), RawInputModifiers.LeftMouseButton);
                window.MouseMove(end, RawInputModifiers.LeftMouseButton);
                window.MouseUp(end, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }
            var tile = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "Add_rise");
            tile.BringIntoView();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Drag(tile.TranslatePoint(new Point(20, 14), window)!.Value, At(140, 7 * 40 + 12));
            var item = Assert.Single(Branch().Children);
            Assert.Empty(Branch().Alternative);
            Drag(At(140, 7 * 40 + 18), At(140, 10 * 40 + 31 + 10 + 31 + 30 + 12));
            Assert.Empty(Branch().Children);
            Assert.Equal(item.Id, Assert.Single(Branch().Alternative).Id);
            UiTestActions.Click(window, "Undo");
            Assert.Equal(item.Id, Assert.Single(Branch().Children).Id);
            Assert.Empty(Branch().Alternative);
        }
        finally
        {
            window.Close();
            await window.DisposalCompletion;
        }
    }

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
            Assert.True(canvas.Appearance.ShowGrid);
            var settings = canvas.Appearance with { BackgroundColor = "#182533", GridSpacing = 32, ShowGrid = false };
            application.UpdatePreferences(value => value with { EffectCanvas = settings });
            await application.Completion;
            Assert.Equal(settings, canvas.Appearance);
            void Add(string key)
            {
                UiTestActions.Click(window, window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "Add_" + key));
            }
            Assert.False(session.CanRun);
            Assert.False(window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PublishDesign").IsEnabled);
            Add("rise");
            Assert.True(session.CanRun, session.Status);
            Assert.Contains("offset(0, -20)", session.ValidSource);
            Add("scale");
            Assert.True(session.CanRun, session.Status);
            Assert.Contains("factor(1.25, 1.25)", session.ValidSource);
            var segment = session.Document.Nodes.Walk().Single(n => n.Kind == "segment");
            Assert.Equal(2, segment.Children.Count(n => n.Kind == "group"));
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
