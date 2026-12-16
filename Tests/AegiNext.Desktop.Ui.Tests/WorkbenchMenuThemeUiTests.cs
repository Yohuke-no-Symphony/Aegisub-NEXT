using AegiNext.Desktop.Layouts;
using AegiNext.Desktop.Menus;
using AegiNext.Desktop.Settings;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

/// <summary>Verify the themes of the workbench window menu, docked title menu, and right-click menu when they are actually opened.</summary>
public sealed class WorkbenchMenuThemeUiTests
{
    /// <summary>The top bar and its narrow interface still use the same sliding mechanism, featuring multiple levels of menus and a keyboard-based selection system.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WindowMenuAndNestedOverflowUseTheWorkbenchPalette(bool overflow)
    {
        await using var context = new MainWindowTestContext();
        await context.Session.ApplicationContext.Initialization;
        context.Session.UpdatePreferences(context.Session.Preferences with { Theme = WorkbenchTheme.DARK, AccentColor = "#C54885" });
        var catalog = new WorkbenchMenuCatalog(context.Window.GetCommand);
        catalog.Update(context.Session.Preferences);
        using var bar = new WindowMenuBar(catalog);
        var window = new Window { Content = bar, Width = 900, Height = 400 };
        try
        {
            window.Show();
            bar.SetAvailableWidth(overflow ? 1 : double.PositiveInfinity);
            window.UpdateLayout();
            var menu = Assert.IsType<Menu>(bar.Content);
            var group = Assert.IsType<MenuItem>(menu.Items[0]);
            OpenAndCheckSubmenu(group);
            if (overflow)
            {
                group = Assert.IsType<MenuItem>(group.Items[0]);
                OpenAndCheckSubmenu(group);
            }
            var leaf = group.Items.OfType<MenuItem>().First(item => item.IsEnabled);
            Assert.True(leaf.Focus(NavigationMethod.Directional));
            Assert.True(leaf.IsSelected);
            var row = UiTestActions.Find<Border>(leaf, "PART_LayoutRoot");
            Assert.Equal(Color.Parse("#C54885"), Assert.IsAssignableFrom<ISolidColorBrush>(row.Background).Color);
            Assert.Equal(new CornerRadius(4), row.CornerRadius);

            var topLevel = TopLevel.GetTopLevel(leaf)!;
            topLevel.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            topLevel.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(group.IsSubMenuOpen);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>The same theme is used for both the panel menu in floating windows and the right-click menu of business controls.</summary>
    [AvaloniaTheory]
    [InlineData(WorkbenchTheme.LIGHT)]
    [InlineData(WorkbenchTheme.DARK)]
    public async Task FloatingPanelMenuAndContextMenuShareTheSameSurface(WorkbenchTheme theme)
    {
        await using var context = new MainWindowTestContext();
        await context.Session.ApplicationContext.Initialization;
        context.Session.UpdatePreferences(context.Session.Preferences with { Theme = theme });
        var main = context.Window;
        main.Layouts.Float(WorkbenchPanelIds.PREVIEW);
        Dispatcher.UIThread.RunJobs();
        var floating = Assert.Single(main.Layouts.FloatingWindows);
        try
        {
            var chrome = main.Panels[WorkbenchPanelIds.PREVIEW].GetVisualAncestors().OfType<WorkbenchToolChromeControl>().Single();
            var button = UiTestActions.Find<Button>(chrome, "PART_MenuButton");
            var flyout = Assert.IsType<MenuFlyout>(chrome.ToolFlyout);
            flyout.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            var item = flyout.Items.OfType<MenuItem>().First(candidate => candidate.IsVisible);
            var presenter = item.GetVisualAncestors().OfType<MenuFlyoutPresenter>().Single();
            AssertSurface(UiTestActions.Find<Border>(presenter, "LayoutRoot"), theme);
            flyout.Hide();

            var anchor = main.Panels[WorkbenchPanelIds.SUBTITLES].GetVisualDescendants().OfType<Control>().First(c => c.ContextMenu is not null);
            var menu = anchor.ContextMenu!;
            menu.Open(anchor);
            Dispatcher.UIThread.RunJobs();
            AssertSurface(Assert.Single(menu.GetVisualChildren().OfType<Border>()), theme);
            menu.Close();
        }
        finally
        {
            floating.Close();
        }
    }

    /// <summary>Both regular and editable drop-down menus follow the theme. For areas where scrolling is required, as well as when clicking on options, the original controls remain in use.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ComboBoxDropDownUsesMenuSurfaceAndKeepsSelectionBehavior(bool editable)
    {
        await using var context = new MainWindowTestContext();
        await context.Session.ApplicationContext.Initialization;
        context.Session.UpdatePreferences(context.Session.Preferences with { Theme = WorkbenchTheme.LIGHT, LightAccentColor = "#C54885", AccentColor = "#AF94E0" });
        var choice = new ComboBox
        {
            ItemsSource = Enumerable.Range(1, 40).Select(index => $"Choice {index}").ToArray(),
            IsEditable = editable,
            MaxDropDownHeight = 140,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
            Margin = new Thickness(12),
            SelectedIndex = 0
        };
        var window = new Window { Content = choice, Width = 280, Height = 360 };
        try
        {
            window.Show();
            window.UpdateLayout();
            choice.IsDropDownOpen = true;
            Dispatcher.UIThread.RunJobs();
            var selected = Assert.IsType<ComboBoxItem>(choice.ContainerFromIndex(0));
            var row = UiTestActions.Find<ContentPresenter>(selected, "PART_ContentPresenter");
            Assert.Equal(Color.Parse("#C54885"), Assert.IsAssignableFrom<ISolidColorBrush>(row.Background).Color);
            Assert.Equal(Color.Parse("#C54885"), Assert.IsAssignableFrom<ISolidColorBrush>(row.BorderBrush).Color);
            Assert.Equal(new CornerRadius(4), row.CornerRadius);
            Assert.Equal(new Thickness(8, 3), row.Padding);
            var surface = selected.GetVisualAncestors().OfType<Border>().Single(border => border.Name == "PopupBorder");
            AssertSurface(surface, WorkbenchTheme.LIGHT);
            context.Session.UpdatePreferences(context.Session.Preferences with { Theme = WorkbenchTheme.DARK });
            Dispatcher.UIThread.RunJobs();
            Assert.True(choice.IsDropDownOpen);
            AssertSurface(surface, WorkbenchTheme.DARK);

            var scroller = selected.GetVisualAncestors().OfType<ScrollViewer>().First();
            TopLevel.GetTopLevel(selected)!.UpdateLayout();
            Assert.True(scroller.Viewport.Height >= 2 * selected.Bounds.Height);
            Assert.True(scroller.Extent.Height > scroller.Viewport.Height);
            var next = Assert.IsType<ComboBoxItem>(choice.ContainerFromIndex(1));
            var popupRoot = TopLevel.GetTopLevel(next)!;
            var point = next.TranslatePoint(new Point(next.Bounds.Width / 2, next.Bounds.Height / 2), popupRoot)!.Value;
            popupRoot.MouseMove(point);
            Assert.Equal(Color.Parse("#AF94E0"), Assert.IsAssignableFrom<ISolidColorBrush>(
                UiTestActions.Find<ContentPresenter>(next, "PART_ContentPresenter").Background).Color);
            popupRoot.MouseDown(point, MouseButton.Left);
            popupRoot.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.False(choice.IsDropDownOpen);
            Assert.Equal(1, choice.SelectedIndex);
        }
        finally
        {
            window.Close();
        }
    }

    private static void OpenAndCheckSubmenu(MenuItem group)
    {
        group.IsSubMenuOpen = true;
        Dispatcher.UIThread.RunJobs();
        var popup = Assert.Single(group.GetTemplateDescendants().OfType<Popup>());
        Assert.True(popup.IsOpen);
        AssertSurface(Assert.IsType<Border>(popup.Child), WorkbenchTheme.DARK);
    }

    private static void AssertSurface(Border border, WorkbenchTheme theme)
    {
        var variant = theme == WorkbenchTheme.DARK ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
        Assert.Equal(variant, border.ActualThemeVariant);
        Assert.Equal(Assert.IsAssignableFrom<ISolidColorBrush>(border.FindResource(variant, "PreviewSurface")).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(border.Background).Color);
        Assert.Equal(Assert.IsAssignableFrom<ISolidColorBrush>(border.FindResource(variant, "PreviewBorder")).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(border.BorderBrush).Color);
        Assert.Equal(new CornerRadius(10), border.CornerRadius);
        Assert.Equal(new Thickness(1), border.BorderThickness);
        Assert.Equal(new Thickness(4), border.Padding);
    }
}
