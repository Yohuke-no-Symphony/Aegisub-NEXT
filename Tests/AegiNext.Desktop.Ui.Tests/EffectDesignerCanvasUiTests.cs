using AegiNext.Application.EffectDesigns;
using AegiNext.Desktop.EffectDesigner;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Material.Icons;
using Material.Icons.Avalonia;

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
            var canvas = window.Editor.FindControl<BlockCanvas>("Blocks")!;
            UiTestActions.Click(window, "Add_if");
            var branchId = session.Selected!.Id;
            EffectDesignNode Branch() => session.Document.Nodes.Walk().Single(n => n.Id == branchId);
            Point At(Rect bounds) => canvas.TranslatePoint(bounds.Center, window)!.Value;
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
            Drag(tile.TranslatePoint(new Point(20, 14), window)!.Value, At(canvas.InsertionBounds(new(branchId, false, 0))));
            var item = Assert.Single(Branch().Children);
            Assert.Empty(Branch().Alternative);
            Drag(At(canvas.NodeBounds(item.Id)), At(canvas.InsertionBounds(new(branchId, true, 0))));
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
            var canvas = window.Editor.FindControl<BlockCanvas>("Blocks")!;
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
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), b => b.Name is "PublishDesign" or "BlockVersions");
            Add("rise");
            Assert.True(session.CanRun, session.Status);
            Assert.Contains("offset(0, -20)", session.ValidSource);
            Add("scale");
            Assert.True(session.CanRun, session.Status);
            Assert.Contains("factor(1.25, 1.25)", session.ValidSource);
            var segment = session.Document.Nodes.Walk().Single(n => n.Kind == "segment");
            var menu = window.Editor.CreateInsertMenu(new(segment.Id, false, 0));
            menu.Open(canvas);
            Dispatcher.UIThread.RunJobs();
            Assert.True(menu.IsOpen);
            var icons = new HashSet<MaterialIconKind>();
            foreach (var kind in BlockPalette.Actions.Concat(["at", "if", "for"]))
            {
                var tile = UiTestActions.Find<Button>(window, "Add_" + kind);
                var glyph = Assert.Single(tile.GetVisualDescendants().OfType<MaterialIcon>());
                var item = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, BlockPalette.Label(kind)));
                var menuIcon = Assert.IsType<MaterialIcon>(item.Icon);
                Assert.Equal(glyph.Kind, menuIcon.Kind);
                Assert.True(menuIcon.IsEffectivelyVisible);
                Assert.True(menuIcon.Bounds.Width > 0 && menuIcon.Bounds.Height > 0);
                Assert.NotEqual(MaterialIconKind.Cog, glyph.Kind);
                Assert.True(glyph.Kind.HasValue);
                Assert.True(icons.Add(glyph.Kind.Value));
            }
            menu.Close();
            Dispatcher.UIThread.RunJobs();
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
            var saved = Assert.Single(application.EffectLibrary.Snapshot.Effects.Presets);
            Assert.Equal(session.ValidSource, saved.Source);
            Assert.False(session.Dirty);
        }
        finally
        {
            window.Close();
            await window.DisposalCompletion;
        }
    }
}
