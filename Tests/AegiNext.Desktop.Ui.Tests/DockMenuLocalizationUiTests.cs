using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Layouts;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class DockMenuLocalizationUiTests
{
    [AvaloniaFact]
    public void DetachedMenuButtonUnsubscribesFromTheSharedFlyoutAndReattaches()
    {
        using var environment = new UiTestEnvironment();
        var chrome = new WorkbenchToolChromeControl();
        var window = new Window { Content = chrome };
        try
        {
            window.Show();
            window.UpdateLayout();
            var button = UiTestActions.Find<Button>(chrome, "PART_MenuButton");
            var menu = Assert.IsType<MenuFlyout>(button.Flyout);
            window.Content = null;
            window.UpdateLayout();
            Assert.Null(button.Flyout);

            window.Content = chrome;
            window.UpdateLayout();
            Assert.Same(menu, button.Flyout);
            window.Close();
            Assert.Null(button.Flyout);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpenTitleMenuUpdatesEveryActionWhenTheLanguageChanges(bool floating)
    {
        await using var context = new MainWindowTestContext();
        var main = context.Window;
        var panel = main.Panels[WorkbenchPanelIds.PREVIEW];
        Window host = main;
        if (floating)
        {
            main.Layouts.Float(WorkbenchPanelIds.PREVIEW);
            Dispatcher.UIThread.RunJobs();
            host = Assert.Single(main.Layouts.FloatingWindows);
        }

        try
        {
            var chrome = panel.GetVisualAncestors().OfType<WorkbenchToolChromeControl>().Single();
            var button = UiTestActions.Find<Button>(chrome, "PART_MenuButton");
            var flyout = Assert.IsType<MenuFlyout>(chrome.ToolFlyout);
            UiTestActions.Click(host, button);
            Assert.True(flyout.IsOpen);
            var items = flyout.Items.OfType<MenuItem>().ToArray();
            var commands = items.Select(item => item.Command).ToArray();
            var visibility = items.Select(item => item.IsVisible).ToArray();
            var actionKeys = new[] { "Float", "Dock", "DockAsDocument", "AutoHide", "Close" };
            foreach (var language in new[] { "zh-CN", "ja-JP", "en-US" })
            {
                Localization.SetLanguage(language);
                Dispatcher.UIThread.RunJobs();
                Assert.True(flyout.IsOpen);
                Assert.Equal(actionKeys.Select(action => Localization.Get("Menus.Dock." + action)),
                    items.Select(item => Assert.IsType<string>(item.Header)));
                Assert.Equal(commands, items.Select(item => item.Command));
                Assert.Equal(visibility, items.Select(item => item.IsVisible));
            }
            flyout.Hide();
        }
        finally
        {
            if (floating)
            {
                host.Close();
            }
        }
    }
}
