using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Views;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class WelcomeWindowUiTests
{
    [AvaloniaFact]
    public async Task SearchAndEnterOpenTheSelectedRecentProject()
    {
        using var environment = new UiTestEnvironment();
        await using var history = new RecentProjectService(environment.DirectoryPath);
        var first = Path.Combine(environment.DirectoryPath, "中文 Project 123.aeginext");
        var second = Path.Combine(environment.DirectoryPath, "Other.aeginext");
        await File.WriteAllTextAsync(first, "first fixture", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(second, "second fixture", TestContext.Current.CancellationToken);
        await history.RecordAsync(first);
        await history.RecordAsync(second);
        string? opened = null;
        var viewModel = new WelcomeViewModel(history, () => Task.CompletedTask,
            path =>
            {
                opened = path;
                return Task.CompletedTask;
            }, () => Task.CompletedTask);
        var window = new WelcomeWindow(viewModel);
        try
        {
            window.Show();
            var search = UiTestActions.Find<TextBox>(window, "ProjectSearchInput");
            Click(window, search, MouseButton.Left);
            window.KeyTextInput("中文");
            var item = Assert.Single(viewModel.Projects);
            Assert.Equal(first, item.Path);
            var list = UiTestActions.Find<ListBox>(window, "RecentProjectList");
            Assert.Same(item, list.SelectedItem);
            Assert.True(ProjectContainer(window, item).Focus());
            UiTestActions.Press(window, Key.Enter);
            Assert.Equal(first, opened);
            Click(window, search, MouseButton.Left);
            search.SelectAll();
            window.KeyTextInput("no match");
            Assert.Empty(viewModel.Projects);
            Assert.True(UiTestActions.Find<TextBlock>(window, "WelcomeEmptyState").IsVisible);
            Assert.Equal("No matching projects", viewModel.EmptyTitle);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task LoadingBlocksContentWithoutCoveringWindowChromeAndLanguageRefreshKeepsSearch()
    {
        using var environment = new UiTestEnvironment();
        await using var history = new RecentProjectService(environment.DirectoryPath);
        var viewModel = new WelcomeViewModel(history, () => Task.CompletedTask,
            _ => Task.CompletedTask, () => Task.CompletedTask, _ => Task.CompletedTask,
            openAbout: () => { }, checkUpdates: () => Task.CompletedTask);
        var window = new WelcomeWindow(viewModel);
        try
        {
            window.Show();
            var search = UiTestActions.Find<TextBox>(window, "ProjectSearchInput");
            Click(window, search, MouseButton.Left);
            window.KeyTextInput("中文123");
            viewModel.Phase = WelcomePhase.OPENING_PROJECT;
            var overlay = UiTestActions.Find<Control>(window, "WelcomeLoadingOverlay");
            Assert.True(overlay.IsVisible);
            Assert.False(search.IsEffectivelyEnabled);
            Assert.False(UiTestActions.Find<Button>(window, "WelcomeNewProjectButton").IsEffectivelyEnabled);
            Assert.False(UiTestActions.Find<Button>(window, "WelcomeOpenProjectButton").IsEffectivelyEnabled);
            Assert.False(UiTestActions.Find<Button>(window, "WelcomeEffectLibraryButton").IsEffectivelyEnabled);
            Assert.False(UiTestActions.Find<Button>(window, "WelcomeSettingsButton").IsEffectivelyEnabled);
            Assert.False(UiTestActions.Find<Button>(window, "WelcomeCheckUpdatesButton").IsEffectivelyEnabled);
            Assert.False(UiTestActions.Find<Button>(window, "WelcomeAboutButton").IsEffectivelyEnabled);
            var overlayBounds = WindowBounds(overlay, window);
            Assert.True(overlayBounds.Contains(WindowBounds(UiTestActions.Find<Control>(window, "WelcomeActionSidebar"), window)));
            Assert.True(overlayBounds.Contains(WindowBounds(UiTestActions.Find<Control>(window, "WelcomeProjectPane"), window)));
            Assert.True(window.TitleBar.IsEffectivelyEnabled);
            Assert.True(WindowBounds(window.TitleBar, window).Bottom <= overlayBounds.Top);

            var previousMessage = viewModel.LoadingMessage;
            Localization.SetLanguage("zh-CN");
            Assert.Equal("欢迎使用 AegiNext", window.Title);
            Assert.Equal("中文123", viewModel.SearchText);
            Assert.Equal("没有匹配的项目", viewModel.EmptyTitle);
            Assert.False(string.IsNullOrWhiteSpace(viewModel.LoadingMessage));
            Assert.NotEqual(previousMessage, viewModel.LoadingMessage);
            var status = UiTestActions.Find<TextBlock>(overlay, "LoadingStatus");
            Assert.Equal(viewModel.LoadingMessage, status.Text);
            Assert.Equal(viewModel.LoadingMessage, AutomationProperties.GetName(status));
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(status));

            viewModel.Phase = WelcomePhase.READY;
            Assert.False(overlay.IsVisible);
            Assert.True(search.IsEffectivelyEnabled);
            Assert.True(UiTestActions.Find<Button>(window, "WelcomeOpenProjectButton").IsEffectivelyEnabled);
            Assert.True(UiTestActions.Find<Button>(window, "WelcomeEffectLibraryButton").IsEffectivelyEnabled);
            Assert.True(UiTestActions.Find<Button>(window, "WelcomeCheckUpdatesButton").IsEffectivelyEnabled);
            Assert.True(UiTestActions.Find<Button>(window, "WelcomeAboutButton").IsEffectivelyEnabled);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RightClickRemovesTheHistoryEntryWithoutOpeningOrDeletingTheProject(bool missing)
    {
        using var environment = new UiTestEnvironment();
        await using var history = new RecentProjectService(environment.DirectoryPath);
        var path = Path.Combine(environment.DirectoryPath, "fixture.aeginext");
        if (!missing)
        {
            await File.WriteAllTextAsync(path, "fixture", TestContext.Current.CancellationToken);
        }
        await history.RecordAsync(path);
        var opened = new List<string?>();
        var viewModel = new WelcomeViewModel(history, () => Task.CompletedTask,
            value =>
            {
                opened.Add(value);
                return Task.CompletedTask;
            }, () => Task.CompletedTask);
        var window = new WelcomeWindow(viewModel);
        ContextMenu? menu = null;
        try
        {
            window.Show();
            var item = Assert.Single(viewModel.Projects);
            Assert.Equal(missing, item.IsUnavailable);
            var entry = ProjectEntry(window, item);
            menu = Assert.Single(entry.GetVisualAncestors().OfType<Border>(), border => border.ContextMenu is not null)
                .ContextMenu;
            Assert.NotNull(menu);

            Click(window, UiTestActions.Find<Border>(entry, "ProjectIcon"), MouseButton.Right);

            Assert.True(menu.IsOpen);
            Assert.Empty(opened);
            var remove = Assert.Single(menu.Items.OfType<MenuItem>(),
                menuItem => Equals(Localization.Get("Welcome.RemoveProject"), menuItem.Header));
            Assert.Same(item, remove.CommandParameter);
            var popup = TopLevel.GetTopLevel(remove);
            Assert.NotNull(popup);
            popup.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
            popup.UpdateLayout();

            Click(popup, remove, MouseButton.Left);
            await (viewModel.RemoveProjectCommand.ExecutionTask ?? Task.CompletedTask);

            Assert.Empty(viewModel.Projects);
            Assert.Empty(history.Entries);
            Assert.Empty(opened);
            Assert.False(menu.IsOpen);
            Assert.Equal(!missing, File.Exists(path));
            if (!missing)
            {
                Assert.Equal("fixture", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
            }
            Assert.Equal("No recent projects", viewModel.EmptyTitle);
        }
        finally
        {
            menu?.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task OnePointerClickOpensTheClickedProjectAndBindsItsStableInitialsIcon()
    {
        using var environment = new UiTestEnvironment();
        await using var history = new RecentProjectService(environment.DirectoryPath);
        var first = Path.Combine(environment.DirectoryPath, "Alpha Beta.aeginext");
        var second = Path.Combine(environment.DirectoryPath, "Other Project.aeginext");
        await File.WriteAllTextAsync(first, "first fixture", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(second, "second fixture", TestContext.Current.CancellationToken);
        await history.RecordAsync(first);
        await history.RecordAsync(second);
        var opened = new List<string?>();
        var viewModel = new WelcomeViewModel(history, () => Task.CompletedTask,
            path =>
            {
                opened.Add(path);
                return Task.CompletedTask;
            }, () => Task.CompletedTask);
        var window = new WelcomeWindow(viewModel) { RequestedThemeVariant = ThemeVariant.Light };
        try
        {
            window.Show();
            Assert.Equal(second, viewModel.SelectedProject!.Path);
            var item = Assert.Single(viewModel.Projects, project => project.Path == first);
            var entry = ProjectEntry(window, item);
            var icon = UiTestActions.Find<Border>(entry, "ProjectIcon");
            var initials = UiTestActions.Find<TextBlock>(entry, "ProjectIconInitials");
            Assert.Equal("AB", initials.Text);
            Assert.Same(item.IconBackground, icon.Background);
            Assert.Same(item.IconForeground, initials.Foreground);
            var rebuilt = new RecentProjectListItem(item.Entry);
            Assert.Equal(Assert.IsType<SolidColorBrush>(item.IconBackground).Color,
                Assert.IsType<SolidColorBrush>(rebuilt.IconBackground).Color);

            Click(window, icon, MouseButton.Left);

            Assert.Equal(first, Assert.Single(opened));
            Assert.Same(item, viewModel.SelectedProject);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task MissingProjectIsMutedAndRejectsPointerAndEnterUntilTheFileReturns()
    {
        using var environment = new UiTestEnvironment();
        await using var history = new RecentProjectService(environment.DirectoryPath);
        var path = Path.Combine(environment.DirectoryPath, "Missing Project.aeginext");
        await history.RecordAsync(path);
        var opened = new List<string?>();
        var viewModel = new WelcomeViewModel(history, () => Task.CompletedTask,
            value =>
            {
                opened.Add(value);
                return Task.CompletedTask;
            }, () => Task.CompletedTask);
        var window = new WelcomeWindow(viewModel) { RequestedThemeVariant = ThemeVariant.Light };
        try
        {
            window.Show();
            var item = Assert.Single(viewModel.Projects);
            var entry = ProjectEntry(window, item);
            var icon = UiTestActions.Find<Border>(entry, "ProjectIcon");
            Assert.True(item.IsUnavailable);
            Assert.Contains("unavailable", entry.Classes);
            Assert.InRange(entry.Opacity, 0.1, 0.9);
            Assert.Equal(Colors.Gainsboro, Assert.IsAssignableFrom<ISolidColorBrush>(icon.Background).Color);
            Assert.Equal(Localization.Get("Welcome.ProjectUnavailable"), item.Availability);
            Assert.True(entry.IsEffectivelyEnabled);
            Assert.False(viewModel.OpenSelectedProjectCommand.CanExecute(null));

            Click(window, icon, MouseButton.Left);
            var container = ProjectContainer(window, item);
            Assert.True(container.Focus());
            UiTestActions.Press(window, Key.Enter);

            Assert.Empty(opened);
            Assert.Single(history.Entries);
            await File.WriteAllTextAsync(path, "restored fixture", TestContext.Current.CancellationToken);
            viewModel.RefreshAvailability();
            UpdateLayout(window);

            Assert.False(item.IsUnavailable);
            Assert.DoesNotContain("unavailable", entry.Classes);
            Assert.Equal(1, entry.Opacity);
            Assert.Same(item.IconBackground, icon.Background);
            Assert.NotEqual(Colors.Gainsboro, Assert.IsAssignableFrom<ISolidColorBrush>(icon.Background).Color);
            Assert.Empty(item.Availability);
            Assert.True(viewModel.OpenSelectedProjectCommand.CanExecute(null));
            Assert.True(container.Focus());
            UiTestActions.Press(window, Key.Enter);
            Assert.Equal(path, Assert.Single(opened));

            Click(window, entry, MouseButton.Left);
            Assert.Equal(new[] { path, path }, opened);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(800, 520, "en-US", false)]
    [InlineData(800, 520, "zh-CN", true)]
    [InlineData(800, 520, "ja-JP", false)]
    [InlineData(1200, 800, "en-US", true)]
    [InlineData(1200, 800, "zh-CN", false)]
    [InlineData(1200, 800, "ja-JP", true)]
    public async Task ActionSidebarAndProjectPaneStayAlignedWithoutClipping(double width, double height,
        string language, bool dark)
    {
        using var environment = new UiTestEnvironment();
        await using var history = new RecentProjectService(environment.DirectoryPath);
        var longName = string.Concat(Enumerable.Repeat("Project 中文 123 ", 10));
        var path = Path.Combine(environment.DirectoryPath, longName + ".aeginext");
        await File.WriteAllTextAsync(path, "fixture", TestContext.Current.CancellationToken);
        await history.RecordAsync(path);
        var viewModel = new WelcomeViewModel(history, () => Task.CompletedTask,
            _ => Task.CompletedTask, () => Task.CompletedTask);
        var window = new WelcomeWindow(viewModel)
        {
            Width = width,
            Height = height,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light
        };
        try
        {
            Localization.SetLanguage(language);
            window.Show();
            UpdateLayout(window);
            var actionSidebar = UiTestActions.Find<Control>(window, "WelcomeActionSidebar");
            var sidebar = WindowBounds(actionSidebar, window);
            var projectPane = WindowBounds(UiTestActions.Find<Control>(window, "WelcomeProjectPane"), window);
            var search = WindowBounds(UiTestActions.Find<TextBox>(window, "ProjectSearchInput"), window);
            var projects = WindowBounds(UiTestActions.Find<ListBox>(window, "RecentProjectList"), window);
            var client = new Rect(window.ClientSize);
            Assert.True(client.Contains(sidebar));
            Assert.True(client.Contains(projectPane));
            Assert.True(sidebar.Right <= projectPane.Left);
            Assert.True(projectPane.Width > sidebar.Width);
            Assert.True(WindowBounds(window.TitleBar, window).Bottom <= sidebar.Top);
            Assert.True(projectPane.Contains(search));
            Assert.True(projectPane.Contains(projects));
            Assert.True(search.Width >= 100 && search.Height >= 32);
            Assert.True(search.Bottom <= projects.Top);

            string[] actionNames = ["WelcomeNewProjectButton", "WelcomeOpenProjectButton",
                "WelcomeEffectLibraryButton", "WelcomeSettingsButton", "WelcomeCheckUpdatesButton", "WelcomeAboutButton"];
            Assert.DoesNotContain(actionSidebar.GetVisualDescendants().OfType<Button>(),
                button => button.Command == viewModel.EffectDesignerCommand);
            var previousBottom = sidebar.Top;
            foreach (var name in actionNames)
            {
                var button = UiTestActions.Find<Button>(window, name);
                var action = WindowBounds(button, window);
                Assert.True(sidebar.Contains(action));
                Assert.True(action.Width > 0 && action.Height >= 32);
                Assert.True(previousBottom <= action.Top);
                previousBottom = action.Bottom;

                var label = Assert.Single(button.GetVisualDescendants().OfType<TextBlock>(), value =>
                    !string.IsNullOrWhiteSpace(value.Text));
                var labelBounds = WindowBounds(label, window);
                Assert.True(action.Contains(labelBounds), $"{name} ({action}) clips its label ({labelBounds}).");
            }

            var entry = ProjectEntry(window, Assert.Single(viewModel.Projects));
            var pathLabel = Assert.Single(entry.GetVisualDescendants().OfType<TextBlock>(),
                label => label.Classes.Contains("project-path"));
            Assert.Equal(path, pathLabel.Text);
            Assert.Equal(TextTrimming.CharacterEllipsis, pathLabel.TextTrimming);
            Assert.True(projects.Contains(WindowBounds(pathLabel, window)));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task MouseWheelScrollsTheRecentProjectsIndependentlyOfTheSidebarAndSearch()
    {
        using var environment = new UiTestEnvironment();
        await using var history = new RecentProjectService(environment.DirectoryPath);
        foreach (var index in Enumerable.Range(1, 16))
        {
            var path = Path.Combine(environment.DirectoryPath, $"Project {index}.aeginext");
            await File.WriteAllTextAsync(path, "fixture", TestContext.Current.CancellationToken);
            await history.RecordAsync(path);
        }
        var viewModel = new WelcomeViewModel(history, () => Task.CompletedTask,
            _ => Task.CompletedTask, () => Task.CompletedTask);
        var window = new WelcomeWindow(viewModel) { Width = 800, Height = 520 };
        try
        {
            window.Show();
            var sidebar = UiTestActions.Find<Control>(window, "WelcomeActionSidebar");
            var search = UiTestActions.Find<TextBox>(window, "ProjectSearchInput");
            var list = UiTestActions.Find<ListBox>(window, "RecentProjectList");
            var scroll = Assert.Single(list.GetVisualDescendants().OfType<ScrollViewer>());
            var sidebarBounds = WindowBounds(sidebar, window);
            var searchBounds = WindowBounds(search, window);
            var previousOffset = scroll.Offset;

            window.MouseWheel(WindowBounds(list, window).Center, new(0, -6), RawInputModifiers.None);
            UpdateLayout(window);

            Assert.True(scroll.Offset.Y > previousOffset.Y);
            Assert.Equal(previousOffset.X, scroll.Offset.X);
            Assert.Equal(sidebarBounds, WindowBounds(sidebar, window));
            Assert.Equal(searchBounds, WindowBounds(search, window));
        }
        finally
        {
            window.Close();
        }
    }

    private static Grid ProjectEntry(WelcomeWindow window, RecentProjectListItem item)
    {
        return Assert.Single(ProjectContainer(window, item).GetVisualDescendants().OfType<Grid>(),
            candidate => candidate.Classes.Contains("project-entry"));
    }

    private static ListBoxItem ProjectContainer(WelcomeWindow window, RecentProjectListItem item)
    {
        UpdateLayout(window);
        var list = UiTestActions.Find<ListBox>(window, "RecentProjectList");
        return Assert.Single(list.GetVisualDescendants().OfType<ListBoxItem>(),
            candidate => ReferenceEquals(candidate.DataContext, item));
    }

    private static void Click(TopLevel host, Control target, MouseButton button)
    {
        var point = target.TranslatePoint(new(target.Bounds.Width / 2, target.Bounds.Height / 2), host);
        Assert.NotNull(point);
        Assert.True(target.Bounds.Width > 0 && target.Bounds.Height > 0);
        host.MouseDown(point.Value, button);
        host.MouseUp(point.Value, button);
        Dispatcher.UIThread.RunJobs();
    }

    private static Rect WindowBounds(Control control, Window window)
    {
        var point = control.TranslatePoint(new(), window);
        Assert.NotNull(point);
        return new(point.Value, control.Bounds.Size);
    }

    private static void UpdateLayout(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}
