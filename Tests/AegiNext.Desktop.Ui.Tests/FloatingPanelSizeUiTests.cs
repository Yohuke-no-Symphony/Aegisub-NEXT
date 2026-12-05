using AegiNext.Desktop.Layouts;
using AegiNext.Desktop.Windowing;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class FloatingPanelSizeUiTests
{
    [AvaloniaTheory]
    [InlineData(WindowState.Maximized)]
    [InlineData(WindowState.Minimized)]
    [InlineData(WindowState.FullScreen)]
    public void SinglePanelRemembersNormalSizeAcrossCloseAndBothFloatingEntryPoints(WindowState state)
    {
        using var environment = new UiTestEnvironment();
        var owner = new Window { Width = 1000, Height = 750 };
        using var layouts = CreateLayouts(owner, environment.DirectoryPath);
        const string id = WorkbenchPanelIds.VIDEO_INFO;
        var normal = new Size(544, 398);
        var store = new WindowSizeStore(environment.DirectoryPath);
        try
        {
            owner.Show();
            layouts.Float(id, new Size(420, 315));
            var host = Assert.Single(layouts.FloatingWindows);
            Resize(host, normal);
            host.WindowState = state;
            Resize(host, new(970, 685));
            var floating = Assert.Single(layouts.Capture().Floating);
            Assert.Equal(normal, new Size(floating.Width, floating.Height));
            host.Close();
            Assert.Equal(new SavedWindowSize(normal.Width, normal.Height), store.Read("dock." + id));

            layouts.Float(id, new Size(420, 315));
            host = Assert.Single(layouts.FloatingWindows);
            Assert.Equal(normal, host.ClientSize);
            host.Close();
            layouts.Show(id);
            layouts.Root.Factory!.FloatDockable(layouts.PanelAdapters[id]);
            Assert.Equal(normal, Assert.Single(layouts.FloatingWindows).ClientSize);
        }
        finally
        {
            foreach (var host in layouts.FloatingWindows)
            {
                host.Close();
            }
            owner.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SavedLayoutOwnsFloatingGeometryAndOnlySinglePanelEditsUpdateItsSize(bool group)
    {
        using var environment = new UiTestEnvironment();
        const string id = WorkbenchPanelIds.VIDEO_INFO;
        var ids = group ? new[] { id, WorkbenchPanelIds.SUBTITLE_DETAILS } : [id];
        var store = new WindowSizeStore(environment.DirectoryPath);
        var global = new SavedWindowSize(620, 470);
        store.Save("dock." + id, global);
        var snapshot = WorkspaceLayoutPresets.Standard with
        {
            HiddenPanelIds = WorkspaceLayoutPresets.Standard.HiddenPanelIds.Except(ids).ToArray(),
            Floating = [new() { Content = WorkspaceLayoutPresets.Tabs(1, ids), X = 80, Y = 70, Width = 420, Height = 320 }]
        };
        var saved = new WorkspaceLayoutFile { Current = snapshot, Presets = [new("custom", "Saved", false, snapshot)] };
        var owner = new Window { Width = 1000, Height = 750 };
        using var layouts = CreateLayouts(owner, environment.DirectoryPath, saved);
        try
        {
            owner.Show();
            var host = Assert.Single(layouts.FloatingWindows);
            Assert.Equal(new Size(420, 320), host.ClientSize);
            host.Close();
            Assert.Equal(global, store.Read("dock." + id));

            Assert.True(await layouts.ApplyPresetAsync("custom"));
            host = Assert.Single(layouts.FloatingWindows);
            var edited = new Size(532, 406);
            Resize(host, edited);
            host.WindowState = WindowState.Maximized;
            Resize(host, new(970, 685));
            var captured = Assert.Single(layouts.Capture().Floating);
            Assert.Equal(edited, new Size(captured.Width, captured.Height));
            host.Close();
            Assert.Equal(group ? global : new(edited.Width, edited.Height), store.Read("dock." + id));
            Assert.Null(store.Read("dock." + WorkbenchPanelIds.SUBTITLE_DETAILS));
        }
        finally
        {
            owner.Close();
        }
    }

    private static WorkbenchLayoutController CreateLayouts(Window owner, string directory, WorkspaceLayoutFile? layout = null)
    {
        var panels = WorkbenchPanelIds.All.ToDictionary(id => id, _ => (Control)new TextBlock());
        var layouts = new WorkbenchLayoutController(owner, panels, directory, () => true, () => { }, _ => { },
            initialLayout: layout);
        owner.Content = layouts.Host;
        return layouts;
    }

    private static void Resize(Window window, Size size)
    {
        window.Width = size.Width;
        window.Height = size.Height;
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}
