using System.Reflection;
using AegiNext.Application;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Views;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

/// <summary>Verified the menu entries related to windows, application metadata, localization settings, and lifecycle aspects.</summary>
public sealed class AboutWindowUiTests
{
    /// <summary>The layout of names with large fonts must accommodate the natural line height of the font, avoiding cutting off the protruding parts of the glyphs.</summary>
    [AvaloniaTheory]
    [InlineData(false, "AegiNext")]
    [InlineData(true, "AegiNext")]
    [InlineData(false, "关于 AegiNext 2026")]
    [InlineData(true, "关于 AegiNext 2026")]
    public void ProductHeadingFitsNaturalFontMetrics(bool darkTheme, string productName)
    {
        using var environment = new UiTestEnvironment();
        var window = new AboutWindow
        {
            RequestedThemeVariant = darkTheme ? ThemeVariant.Dark : ThemeVariant.Light
        };
        try
        {
            window.Show();
            var heading = UiTestActions.Find<TextBlock>(window, "AboutProductName");
            heading.Text = productName;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            using var naturalLayout = new TextLayout(productName,
                new Typeface(heading.FontFamily, heading.FontStyle, heading.FontWeight, heading.FontStretch),
                heading.FontSize, heading.Foreground);

            Assert.True(heading.TextLayout.Height >= naturalLayout.Height,
                $"The title line height {heading.TextLayout.Height} is below the font's required height {naturalLayout.Height}.");
            Assert.True(heading.Bounds.Height >= naturalLayout.Height,
                $"The title control height {heading.Bounds.Height} is below the font's required height {naturalLayout.Height}.");
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>The welcome page is reused for the window, and it will be closed when the workbench takes over.</summary>
    [AvaloniaFact]
    public async Task WelcomeSidebarReusesAboutWindowAndClosesItWhenOpeningTheWorkbench()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        var request = new ProjectCreationRequest("About entry project", environment.DirectoryPath);
        var dialogs = new StartupTestDialogService { NewProjectRequest = request };
        await using var coordinator = new DesktopStartupCoordinator(_ => { }, () => { }, dialogs: dialogs);
        coordinator.Start();
        await coordinator.StartupCompletion;
        var welcome = coordinator.WelcomeWindow;

        UiTestActions.Click(welcome, "WelcomeAboutButton");
        var about = Assert.Single(welcome.OwnedWindows.OfType<AboutWindow>());
        Assert.True(about.IsVisible);
        Assert.Equal("AegiNext", UiTestActions.Find<TextBlock>(about, "AboutProductName").Text);
        UiTestActions.Click(welcome, "WelcomeAboutButton");
        Assert.Same(about, Assert.Single(welcome.OwnedWindows.OfType<AboutWindow>()));

        UiTestActions.Click(welcome, "WelcomeNewProjectButton");
        await welcome.ViewModel.NewProjectCommand.ExecutionTask!;
        Assert.IsType<MainWindow>(coordinator.MainWindow);
        Assert.False(about.IsVisible);
    }

    /// <summary>The unified menu opens a single window and displays the published metadata along with the current year's copyright information.</summary>
    [AvaloniaFact]
    public async Task HelpMenuOpensOneAboutWindowAndReopeningRegistersANewWindow()
    {
        await using var context = new MainWindowTestContext();
        var main = context.Window;
        var menu = Assert.IsType<NativeMenu>(NativeMenu.GetMenu(main));
        var help = Assert.Single(menu.Items.OfType<NativeMenuItem>(), item => item.Header == "Help");
        var command = main.GetCommand(WorkbenchCommand.OPEN_ABOUT);
        var about = Assert.Single(help.Menu!.Items.OfType<NativeMenuItem>(), item => ReferenceEquals(item.Command, command));
        Assert.Equal("About", about.Header);
        Assert.Same(command, about.Command);
        Assert.True(command.CanExecute(null));

        command.Execute(null);
        var window = Assert.Single(main.OwnedWindows.OfType<AboutWindow>());
        Assert.Contains(window, context.WindowRegistry.Windows);
        Assert.Equal("AegiNext", UiTestActions.Find<TextBlock>(window, "AboutProductName").Text);
        var assemblyVersion = typeof(AboutWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        Assert.Equal(assemblyVersion, UiTestActions.Find<TextBlock>(window, "AboutVersion").Text);
        Assert.Equal($"Copyright © {DateTime.Now.Year} yosymph.org.", UiTestActions.Find<TextBlock>(window, "AboutCopyright").Text);
        Assert.Equal("Opensource under GPLv3 license.", UiTestActions.Find<TextBlock>(window, "AboutLicense").Text);
        var image = UiTestActions.Find<Image>(window, "AboutApplicationIcon");
        var bitmap = Assert.IsType<Bitmap>(image.Source);
        Assert.Equal(256, bitmap.PixelSize.Width);
        Assert.Equal(256, bitmap.PixelSize.Height);

        command.Execute(null);
        Assert.Same(window, Assert.Single(main.OwnedWindows.OfType<AboutWindow>()));
        UiTestActions.Click(window, "AboutCloseButton");
        Assert.False(window.IsVisible);
        Assert.DoesNotContain(window, context.WindowRegistry.Windows);

        command.Execute(null);
        var reopened = Assert.Single(main.OwnedWindows.OfType<AboutWindow>());
        Assert.NotSame(window, reopened);
        Assert.Contains(reopened, context.WindowRegistry.Windows);
        reopened.Close();
    }

    /// <summary>The language and theme can be switched instantly, resulting in immediate updates to the title and menu. The information area remains in its original layout.</summary>
    [AvaloniaFact]
    public async Task AboutWindowRefreshesLanguageAndFitsItsContentInBothThemes()
    {
        await using var context = new MainWindowTestContext();
        context.Window.GetCommand(WorkbenchCommand.OPEN_ABOUT).Execute(null);
        var window = Assert.Single(context.Window.OwnedWindows.OfType<AboutWindow>());
        try
        {
            Assert.Equal("About AegiNext", window.Title);
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                window.RequestedThemeVariant = theme;
                Localization.SetLanguage("zh-CN");
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal("关于 AegiNext", window.Title);
                Assert.Equal("关于 AegiNext", window.TitleBar.Title);
                Assert.Equal("关闭", UiTestActions.Find<Button>(window, "AboutCloseButton").Content);
                var root = Assert.IsType<NativeMenu>(NativeMenu.GetMenu(context.Window));
                var help = Assert.Single(root.Items.OfType<NativeMenuItem>(), item => item.Header == "帮助");
                var aboutCommand = context.Window.GetCommand(WorkbenchCommand.OPEN_ABOUT);
                var aboutItem = Assert.Single(help.Menu!.Items.OfType<NativeMenuItem>(), item => ReferenceEquals(item.Command, aboutCommand));
                Assert.Equal("关于", aboutItem.Header);
                foreach (var name in new[] { "AboutApplicationIcon", "AboutProductName", "AboutVersion", "AboutCopyright", "AboutLicense", "AboutCloseButton" })
                {
                    var control = UiTestActions.Find<Control>(window, name);
                    Assert.True(control.Bounds.Width > 0 && control.Bounds.Height > 0, name);
                    var origin = control.TranslatePoint(default, window)!.Value;
                    Assert.InRange(origin.X, 0, window.ClientSize.Width - control.Bounds.Width);
                    Assert.InRange(origin.Y, 0, window.ClientSize.Height - control.Bounds.Height);
                }
                Localization.SetLanguage("en-US");
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("About AegiNext", window.Title);
                Assert.Equal("Close", UiTestActions.Find<Button>(window, "AboutCloseButton").Content);
            }
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>When the main window is released, the related window is closed, and the window registration is cleared.</summary>
    [AvaloniaFact]
    public async Task DisposingMainWindowClosesItsAboutWindow()
    {
        var context = new MainWindowTestContext();
        var window = context.Window;
        window.GetCommand(WorkbenchCommand.OPEN_ABOUT).Execute(null);
        var about = Assert.Single(window.OwnedWindows.OfType<AboutWindow>());
        await context.DisposeAsync();
        Assert.False(about.IsVisible);
        Assert.Empty(context.WindowRegistry.Windows);
    }
}
