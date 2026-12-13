using AegiNext.Desktop.Layouts;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using Dock.Model.Controls;
using Dock.Model.Core;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class FloatingPanelReturnUiTests
{
    [AvaloniaFact]
    public void PointerDragOutOfTheWorkspaceRecordsTheAnchorBeforeTheContainerCollapses()
    {
        using var environment = new UiTestEnvironment();
        var owner = new Window { Width = 1200, Height = 800 };
        using var layouts = Create(owner, environment, WorkspaceLayoutPresets.Split("horizontal", 1,
            WorkspaceLayoutPresets.Tabs(0.6, "styles", "preview"), WorkspaceLayoutPresets.Tabs(0.4, "timeline")));
        try
        {
            owner.Show(); Flush(owner);
            var panel = layouts.PanelAdapters[WorkbenchPanelIds.PREVIEW];
            var container = panel.Owner;
            var tab = owner.GetVisualDescendants().OfType<ToolTabStripItem>().Single(value => ReferenceEquals(value.DataContext, panel));
            var start = tab.TranslatePoint(new Point(tab.Bounds.Width / 2, tab.Bounds.Height / 2), owner)!.Value;
            var outside = new Point(-150, -150);
            owner.MouseDown(start, MouseButton.Left);
            owner.MouseMove(start + new Vector(20, 0));
            owner.MouseMove(outside);
            owner.MouseUp(outside, MouseButton.Left);
            Flush(owner);
            Assert.Same(container, panel.ReturnPosition!.Container);
            ClickFloat(Assert.Single(layouts.FloatingWindows), panel);
            Assert.Empty(layouts.FloatingWindows);
            Assert.Same(container, panel.Owner);
        }
        finally { layouts.Dispose(); owner.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void MenuAndDragWindowEntryReturnToTheOriginalTabIndexWithoutCommittingDrafts(bool drag)
    {
        using var environment = new UiTestEnvironment();
        var owner = new Window { Width = 1200, Height = 800 };
        var commits = 0;
        using var layouts = Create(owner, environment, WorkspaceLayoutPresets.Split("horizontal", 1,
            WorkspaceLayoutPresets.Tabs(0.6, "styles", "preview", "effects"),
            WorkspaceLayoutPresets.Tabs(0.4, "timeline")), () => { commits++; return true; });
        try
        {
            owner.Show(); Flush(owner);
            var panel = layouts.PanelAdapters[WorkbenchPanelIds.PREVIEW];
            var original = Assert.IsAssignableFrom<IToolDock>(panel.Owner);
            Assert.IsType<TextBox>(panel.View).Text = "uncommitted draft";
            if (drag)
            {
                // The Dock drag service and the menu both delegate to this factory entry before removing the source.
                layouts.Root.Factory!.SplitToWindow(original, panel, 80, 90, 500, 360);
            }
            else
            {
                ClickFloat(owner, panel);
            }
            var floating = Assert.Single(layouts.FloatingWindows);
            var saved = Assert.IsType<WorkbenchDockReturnPosition>(panel.ReturnPosition);
            Assert.Same(original, saved.Container);
            Assert.Equal(1, saved.TabIndex);
            Assert.Equal("styles", saved.SiblingPanelId);
            Assert.False(saved.BeforeSibling);
            ClickFloat(floating, panel);

            Assert.Empty(layouts.FloatingWindows);
            Assert.Same(original, panel.Owner);
            Assert.Equal(new[] { "styles", "preview", "effects" }, original.VisibleDockables!.Select(value => value.Id));
            Assert.Same(owner, TopLevel.GetTopLevel(panel.View));
            Assert.Equal("uncommitted draft", Assert.IsType<TextBox>(panel.View).Text);
            Assert.Equal(0, commits);
            WorkspaceLayoutValidator.Validate(layouts.Capture());
        }
        finally { layouts.Dispose(); owner.Close(); }
    }

    [AvaloniaFact]
    public void CollapsedTabContainerReturnsToItsSurvivingParentSlotAndProportion()
    {
        using var environment = new UiTestEnvironment();
        var owner = new Window { Width = 1200, Height = 800 };
        using var layouts = Create(owner, environment, WorkspaceLayoutPresets.Split("horizontal", 1,
            WorkspaceLayoutPresets.Tabs(0.2, "styles"), WorkspaceLayoutPresets.Tabs(0.3, "preview"),
            WorkspaceLayoutPresets.Tabs(0.5, "timeline")));
        try
        {
            owner.Show(); Flush(owner);
            var panel = layouts.PanelAdapters[WorkbenchPanelIds.PREVIEW];
            var parent = Assert.IsAssignableFrom<IDock>(panel.Owner!.Owner);
            layouts.Float(panel.Id);
            Assert.DoesNotContain(panel.ReturnPosition!.Container, WorkbenchDockSnapshotCodec.Enumerate(layouts.Root));
            ClickFloat(Assert.Single(layouts.FloatingWindows), panel);

            Assert.Same(parent, panel.Owner!.Owner);
            Assert.Equal(new[] { "styles", "preview", "timeline" }, layouts.Capture().Main.Children
                .Select(value => Assert.Single(value.Children).PanelId));
            Assert.Equal(new[] { 0.2, 0.3, 0.5 }, layouts.Capture().Main.Children.Select(value => Math.Round(value.Proportion, 6)));
            Assert.Empty(layouts.FloatingWindows);
        }
        finally { layouts.Dispose(); owner.Close(); }
    }

    [AvaloniaFact]
    public void RemovedContainerAndParentReturnBesideTheOneRememberedSibling()
    {
        using var environment = new UiTestEnvironment();
        var owner = new Window { Width = 1200, Height = 800 };
        using var layouts = Create(owner, environment, WorkspaceLayoutPresets.Split("vertical", 1,
            WorkspaceLayoutPresets.Split("horizontal", 0.7, WorkspaceLayoutPresets.Tabs(0.4, "preview"),
                WorkspaceLayoutPresets.Tabs(0.6, "styles")), WorkspaceLayoutPresets.Tabs(0.3, "timeline")));
        try
        {
            owner.Show(); Flush(owner);
            var panel = layouts.PanelAdapters[WorkbenchPanelIds.PREVIEW];
            layouts.Float(panel.Id);
            var saved = panel.ReturnPosition!;
            Assert.Equal("styles", saved.SiblingPanelId);
            Assert.Equal(DockOperation.Left, saved.SiblingOperation);
            Assert.DoesNotContain(saved.ParentContainer!, WorkbenchDockSnapshotCodec.Enumerate(layouts.Root));
            ClickFloat(Assert.Single(layouts.FloatingWindows), panel);

            var sibling = layouts.PanelAdapters[WorkbenchPanelIds.STYLES];
            Assert.Same(panel.Owner!.Owner, sibling.Owner!.Owner);
            Assert.Equal(Orientation.Horizontal, Assert.IsAssignableFrom<IProportionalDock>(panel.Owner.Owner).Orientation);
            Assert.Equal(new[] { "preview", "styles" }, WorkbenchDockSnapshotCodec.Enumerate(panel.Owner.Owner!)
                .OfType<WorkbenchDockPanel>().Select(value => value.Id));
            Assert.Equal(0.4, panel.Owner.Proportion, 6);
            Assert.Empty(layouts.FloatingWindows);
        }
        finally { layouts.Dispose(); owner.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void TabSiblingFallbackKeepsItsSavedSideAfterTheSiblingMovesToAnotherContainer(bool before)
    {
        using var environment = new UiTestEnvironment();
        var owner = new Window { Width = 1200, Height = 800 };
        using var layouts = Create(owner, environment, WorkspaceLayoutPresets.Split("horizontal", 1,
            WorkspaceLayoutPresets.Tabs(0.6, before ? ["preview", "styles"] : ["styles", "preview"]),
            WorkspaceLayoutPresets.Tabs(0.4, "timeline")));
        try
        {
            owner.Show(); Flush(owner);
            var panel = layouts.PanelAdapters[WorkbenchPanelIds.PREVIEW];
            var sibling = layouts.PanelAdapters[WorkbenchPanelIds.STYLES];
            layouts.Float(panel.Id);
            var source = Assert.IsAssignableFrom<IDock>(sibling.Owner);
            var target = Assert.IsAssignableFrom<IDock>(layouts.PanelAdapters[WorkbenchPanelIds.TIMELINE].Owner);
            layouts.Root.Factory!.MoveDockable(source, target, sibling, target.ActiveDockable);
            // Replace the old split with the surviving group, as a later workspace rearrangement can do.
            var removedParent = panel.ReturnPosition!.ParentContainer!;
            layouts.Root.Factory.RemoveDockable(target, false);
            layouts.Root.Factory.RemoveDockable(removedParent, true);
            layouts.Root.Factory.AddDockable(layouts.Root, target);
            layouts.Root.ActiveDockable = target;
            Assert.DoesNotContain(panel.ReturnPosition!.ParentContainer!, WorkbenchDockSnapshotCodec.Enumerate(layouts.Root));
            ClickFloat(Assert.Single(layouts.FloatingWindows), panel);

            Assert.Same(target, panel.Owner);
            var order = target.VisibleDockables!.ToList();
            Assert.Equal(before ? -1 : 1, order.IndexOf(panel) - order.IndexOf(sibling));
            Assert.Empty(layouts.FloatingWindows);
        }
        finally { layouts.Dispose(); owner.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(DockOperation.Left)]
    [InlineData(DockOperation.Right)]
    [InlineData(DockOperation.Top)]
    [InlineData(DockOperation.Bottom)]
    public void MissingContainersAndHiddenSiblingFallBackToTheSavedWindowEdge(DockOperation edge)
    {
        using var environment = new UiTestEnvironment();
        var horizontal = edge is DockOperation.Left or DockOperation.Right;
        var before = edge is DockOperation.Left or DockOperation.Top;
        var preview = WorkspaceLayoutPresets.Tabs(0.2, "preview");
        var styles = WorkspaceLayoutPresets.Tabs(0.8, "styles");
        var inner = WorkspaceLayoutPresets.Split(horizontal ? "horizontal" : "vertical", 0.7,
            before ? preview : styles, before ? styles : preview);
        var owner = new Window { Width = 1200, Height = 800 };
        using var layouts = Create(owner, environment, WorkspaceLayoutPresets.Split(horizontal ? "vertical" : "horizontal", 1,
            inner, WorkspaceLayoutPresets.Tabs(0.3, "timeline")));
        try
        {
            owner.Show(); Flush(owner);
            var panel = layouts.PanelAdapters[WorkbenchPanelIds.PREVIEW];
            layouts.Float(panel.Id);
            Assert.Equal(edge, panel.ReturnPosition!.WindowEdge);
            var siblingContainer = Assert.IsAssignableFrom<IDock>(layouts.PanelAdapters[WorkbenchPanelIds.STYLES].Owner);
            layouts.Hide(WorkbenchPanelIds.STYLES);
            // Hiding can leave an empty group for Show to reuse. Remove it to exercise the missing-anchor fallback.
            if (WorkbenchDockSnapshotCodec.Enumerate(layouts.Root).Contains(siblingContainer))
            {
                layouts.Root.Factory!.RemoveDockable(siblingContainer, true);
            }
            ClickFloat(Assert.Single(layouts.FloatingWindows), panel);

            var main = layouts.Capture().Main;
            Assert.Equal(horizontal ? "horizontal" : "vertical", main.Orientation);
            Assert.Equal(before ? new[] { "preview", "timeline" } : new[] { "timeline", "preview" },
                main.Children.Select(value => Assert.Single(PanelIds(value))));
            Assert.Contains("styles", layouts.Capture().HiddenPanelIds);
            Assert.Same(owner, TopLevel.GetTopLevel(panel.View));
            Assert.Empty(layouts.FloatingWindows);
        }
        finally { layouts.Dispose(); owner.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void WholeGroupFloatCapturesEveryTabBeforeRemovalAndReturnsInOrder(bool dragGroup)
    {
        using var environment = new UiTestEnvironment();
        var owner = new Window { Width = 1200, Height = 800 };
        using var layouts = Create(owner, environment, WorkspaceLayoutPresets.Split("horizontal", 1,
            WorkspaceLayoutPresets.Tabs(0.6, "styles", "preview", "effects"),
            WorkspaceLayoutPresets.Tabs(0.4, "timeline")));
        try
        {
            owner.Show(); Flush(owner);
            var panel = layouts.PanelAdapters[WorkbenchPanelIds.PREVIEW];
            var container = Assert.IsAssignableFrom<IToolDock>(panel.Owner);
            if (dragGroup)
            {
                layouts.Root.Factory!.SplitToWindow((IDock)container.Owner!, container, 80, 90, 500, 360);
            }
            else
            {
                layouts.Root.Factory!.FloatAllDockables(panel);
            }
            foreach (var id in new[] { "styles", "preview", "effects" })
            {
                Assert.Same(container, layouts.PanelAdapters[id].ReturnPosition!.Container);
            }
            layouts.Root.Factory!.FloatAllDockables(panel);
            Flush(owner);

            Assert.Empty(layouts.FloatingWindows);
            var target = Assert.IsAssignableFrom<IToolDock>(panel.Owner);
            Assert.Equal(new[] { "styles", "preview", "effects" }, target.VisibleDockables!.Select(value => value.Id));
            foreach (var value in target.VisibleDockables!.OfType<WorkbenchDockPanel>())
            {
                layouts.Activate(value.Id);
                Flush(owner);
                Assert.Same(owner, TopLevel.GetTopLevel(value.View));
            }
            WorkspaceLayoutValidator.Validate(layouts.Capture());
        }
        finally { layouts.Dispose(); owner.Close(); }
    }

    [AvaloniaFact]
    public void ReturningOneFloatingTabLeavesTheOthersAliveAndTheyReuseTheRebuiltContainer()
    {
        using var environment = new UiTestEnvironment();
        var owner = new Window { Width = 1200, Height = 800 };
        using var layouts = Create(owner, environment, WorkspaceLayoutPresets.Split("horizontal", 1,
            WorkspaceLayoutPresets.Tabs(0.6, "styles", "preview", "effects"),
            WorkspaceLayoutPresets.Tabs(0.4, "timeline")));
        try
        {
            owner.Show(); Flush(owner);
            var panel = layouts.PanelAdapters[WorkbenchPanelIds.PREVIEW];
            layouts.Root.Factory!.FloatAllDockables(panel);
            var floating = Assert.Single(layouts.FloatingWindows);
            ClickFloat(floating, panel);
            Assert.Same(floating, Assert.Single(layouts.FloatingWindows));
            Assert.Same(owner, TopLevel.GetTopLevel(panel.View));
            Assert.Same(floating, TopLevel.GetTopLevel(layouts.PanelAdapters[WorkbenchPanelIds.STYLES].View));
            layouts.Root.Factory!.FloatAllDockables(layouts.PanelAdapters[WorkbenchPanelIds.STYLES]);
            Flush(owner);

            Assert.Empty(layouts.FloatingWindows);
            Assert.Equal(new[] { "styles", "preview", "effects" }, ((IDock)panel.Owner!).VisibleDockables!.Select(value => value.Id));
        }
        finally { layouts.Dispose(); owner.Close(); }
    }

    [AvaloniaFact]
    public void ReturningGroupTabsInReverseOrderPreservesTheirOriginalOrder()
    {
        using var environment = new UiTestEnvironment();
        var owner = new Window { Width = 1200, Height = 800 };
        using var layouts = Create(owner, environment, WorkspaceLayoutPresets.Split("horizontal", 1,
            WorkspaceLayoutPresets.Tabs(0.6, "styles", "preview", "effects"),
            WorkspaceLayoutPresets.Tabs(0.4, "timeline")));
        try
        {
            owner.Show(); Flush(owner);
            layouts.Root.Factory!.FloatAllDockables(layouts.PanelAdapters["preview"]);
            foreach (var id in new[] { "effects", "preview", "styles" })
            {
                ClickFloat(Assert.Single(layouts.FloatingWindows), layouts.PanelAdapters[id]);
            }
            Assert.Empty(layouts.FloatingWindows);
            Assert.Equal(new[] { "styles", "preview", "effects" },
                ((IDock)layouts.PanelAdapters["preview"].Owner!).VisibleDockables!.Select(value => value.Id));
        }
        finally { layouts.Dispose(); owner.Close(); }
    }

    [AvaloniaFact]
    public void DraggingAnAlreadyFloatingPanelPreservesItsAnchorAndEachNewFloatRefreshesIt()
    {
        using var environment = new UiTestEnvironment();
        var owner = new Window { Width = 1200, Height = 800 };
        using var layouts = Create(owner, environment, WorkspaceLayoutPresets.Split("horizontal", 1,
            WorkspaceLayoutPresets.Tabs(0.6, "styles", "preview"), WorkspaceLayoutPresets.Tabs(0.4, "timeline")));
        try
        {
            owner.Show(); Flush(owner);
            var panel = layouts.PanelAdapters[WorkbenchPanelIds.PREVIEW];
            layouts.Float(panel.Id);
            var saved = panel.ReturnPosition;
            layouts.Root.Factory!.SplitToWindow((IDock)panel.Owner!, panel, 180, 190, 500, 360);
            Assert.Same(saved, panel.ReturnPosition);
            ClickFloat(Assert.Single(layouts.FloatingWindows), panel);
            var source = Assert.IsAssignableFrom<IDock>(panel.Owner);
            var target = Assert.IsAssignableFrom<IDock>(layouts.PanelAdapters[WorkbenchPanelIds.TIMELINE].Owner);
            layouts.Root.Factory.MoveDockable(source, target, panel, target.ActiveDockable);
            layouts.Float(panel.Id);
            Assert.Same(target, panel.ReturnPosition!.Container);
            ClickFloat(Assert.Single(layouts.FloatingWindows), panel);
            Assert.Same(target, panel.Owner);
            Assert.Empty(layouts.FloatingWindows);
        }
        finally { layouts.Dispose(); owner.Close(); }
    }

    private static WorkbenchLayoutController Create(Window owner, UiTestEnvironment environment, LayoutNodeSnapshot main,
        Func<bool>? commit = null)
    {
        var visible = PanelIds(main).ToHashSet();
        var layouts = new WorkbenchLayoutController(owner,
            WorkbenchPanelIds.All.ToDictionary(id => id, _ => (Control)new TextBox { Text = "draft" }),
            environment.DirectoryPath, commit ?? (() => true), () => { }, _ => { }, initialLayout: new()
            {
                Current = new() { Main = main, HiddenPanelIds = WorkbenchPanelIds.All.Except(visible).ToArray(),
                    FocusedPanelId = "preview" }
            });
        owner.Content = layouts.Host;
        return layouts;
    }

    private static IEnumerable<string> PanelIds(LayoutNodeSnapshot node) => node.PanelId is { } id
        ? [id] : node.Children.SelectMany(PanelIds);

    private static void ClickFloat(Window host, WorkbenchDockPanel panel)
    {
        panel.Factory!.SetActiveDockable(panel);
        Flush(host);
        var chrome = panel.View.GetVisualAncestors().OfType<WorkbenchToolChromeControl>().Single();
        var button = chrome.GetVisualDescendants().OfType<Button>().Single(value => value.Name == "PART_MenuButton");
        var menu = Assert.IsType<MenuFlyout>(button.Flyout);
        Click(host, button);
        Flush(host);
        try
        {
            var item = menu.Items.OfType<MenuItem>().First();
            var popup = Assert.IsAssignableFrom<TopLevel>(TopLevel.GetTopLevel(item));
            Click(popup, item);
        }
        finally { menu.Hide(); }
        Dispatcher.UIThread.RunJobs();
        if (host.IsVisible) Flush(host);
    }

    private static void Click(TopLevel host, Control control)
    {
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host)!.Value;
        host.MouseDown(point, MouseButton.Left);
        host.MouseUp(point, MouseButton.Left);
    }

    private static void Flush(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}
