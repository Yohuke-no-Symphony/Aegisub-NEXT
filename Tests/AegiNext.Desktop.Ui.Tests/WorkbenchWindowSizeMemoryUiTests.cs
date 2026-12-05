using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Views;
using AegiNext.Desktop.Windowing;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class WorkbenchWindowSizeMemoryUiTests
{
    [AvaloniaFact]
    public async Task MainWorkbenchRestoresItsSizeBeforeItsFirstLayout()
    {
        using var environment = new UiTestEnvironment();
        new WindowSizeStore(environment.DirectoryPath).Save(typeof(MainWindow).FullName!, new(982, 700));
        using var sizes = new WorkbenchWindowSizeMemory(environment.DirectoryPath);
        await using var context = new MainWindowTestContext();
        Assert.Equal(new Size(982, 700), new Size(context.Window.Width, context.Window.Height));
    }

    [AvaloniaTheory]
    [InlineData(WindowState.Maximized)]
    [InlineData(WindowState.Minimized)]
    [InlineData(WindowState.FullScreen)]
    public void ReopenedWindowsRestoreTheirOwnLastNormalSizeAcrossLifetimes(WindowState closingState)
    {
        using var environment = new UiTestEnvironment();
        var welcomeSize = new Size(914, 603);
        var settingsSize = new Size(908, 614);
        using (var sizes = new WorkbenchWindowSizeMemory(environment.DirectoryPath))
        {
            var welcome = new WelcomeWindow();
            var settings = new SettingsWindow();
            try
            {
                welcome.Show();
                Resize(welcome, welcomeSize);
                settings.Show(welcome);
                Resize(settings, settingsSize);
                welcome.WindowState = closingState;
                Resize(welcome, new(1100, 700));
            }
            finally
            {
                settings.Close();
                welcome.Close();
            }
        }

        using var reopenedSizes = new WorkbenchWindowSizeMemory(environment.DirectoryPath);
        var reopened = new WelcomeWindow();
        var reopenedSettings = new SettingsWindow();
        try
        {
            reopened.Show();
            reopenedSettings.Show(reopened);
            Assert.Equal(WindowState.Normal, reopened.WindowState);
            Assert.Equal(welcomeSize, new Size(reopened.Width, reopened.Height));
            Assert.Equal(settingsSize, new Size(reopenedSettings.Width, reopenedSettings.Height));
        }
        finally
        {
            reopenedSettings.Close();
            reopened.Close();
        }
    }

    [AvaloniaFact]
    public void RestoreHonorsWindowBoundsAndLeavesFixedWindowsAtTheirDesignedSize()
    {
        using var environment = new UiTestEnvironment();
        var store = new WindowSizeStore(environment.DirectoryPath);
        store.Save(typeof(WelcomeWindow).FullName!, new(100_000, 1));
        store.Save(typeof(AboutWindow).FullName!, new(700, 700));
        using var sizes = new WorkbenchWindowSizeMemory(environment.DirectoryPath);
        var welcome = new WelcomeWindow();
        var about = new AboutWindow();
        try
        {
            var designedWidth = about.Width;
            welcome.Show();
            about.Show(welcome);
            var screen = welcome.Screens.ScreenFromWindow(welcome) ?? welcome.Screens.Primary!;
            Assert.InRange(welcome.Width, welcome.MinWidth, screen.WorkingArea.Width / screen.Scaling);
            Assert.Equal(welcome.MinHeight, welcome.Height);
            Assert.Equal(designedWidth, about.Width);
        }
        finally
        {
            about.Close();
            welcome.Close();
        }
    }

    private static void Resize(Window window, Size size)
    {
        window.Width = size.Width;
        window.Height = size.Height;
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }
}
