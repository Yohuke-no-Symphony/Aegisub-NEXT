using AegiNext.Application;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Updates;
using AegiNext.Desktop.Views;
using AegiNext.Rendering.Fonts;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Ui.Tests.Updates;

/// <summary>Verify the number of startup checks, input on the welcome page, and the lifecycle of the shared workbench.</summary>
public sealed class UpdateStartupUiTests
{
    /// <summary>Automatic checking is waiting for initialization to complete before using the loaded publishing channels.</summary>
    [AvaloniaFact]
    public async Task AutomaticCheckWaitsForInitializationAndUsesTheSelectedChannel()
    {
        using var environment = new UiTestEnvironment();
        var catalog = new TaskCompletionSource<SystemFontCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fonts = new SubtitleFontSelectionService(() => catalog.Task);
        var source = new UpdateUiReleaseSource((channel, _) =>
        {
            Assert.Equal(UpdateChannel.STABLE, channel);
            return Task.FromResult<UpdateRelease?>(null);
        });
        using (var store = new WorkbenchPreferencesStore(environment.DirectoryPath))
        {
            await store.SaveAsync(new() { AutoCheckUpdates = true, UpdateChannel = UpdateChannel.STABLE });
        }
        await using var application = new DesktopApplicationContext(new(environment.DirectoryPath),
            fontSelectionService: fonts, updateReleaseSource: source);
        await using var coordinator = new DesktopStartupCoordinator(_ => { }, () => { }, application);
        try
        {
            coordinator.Start();
            Dispatcher.UIThread.RunJobs();

            Assert.True(coordinator.WelcomeWindow.IsVisible);
            Assert.False(application.Initialization.IsCompleted);
            Assert.Equal(0, source.CallCount);

            catalog.TrySetResult(SystemFontCatalog.Empty);
            await coordinator.AutomaticUpdateCheck;
            Assert.Equal(1, source.CallCount);
            Assert.Empty(coordinator.WelcomeWindow.OwnedWindows);
        }
        finally
        {
            catalog.TrySetResult(SystemFontCatalog.Empty);
            await coordinator.DisposeAsync();
        }
    }

    /// <summary>Once the process is initiated, the welcome page will be displayed immediately. No update requests will be sent until initialization is complete.</summary>
    [AvaloniaFact]
    public async Task WelcomeIsVisibleBeforeInitializationAndUpdateChecksWaitForIt()
    {
        using var environment = new UiTestEnvironment();
        var projectPath = Path.Combine(environment.DirectoryPath, "Recent project.aeginext");
        await File.WriteAllTextAsync(projectPath, "history fixture", TestContext.Current.CancellationToken);
        await using (var history = new RecentProjectService(environment.DirectoryPath))
        {
            await history.RecordAsync(projectPath);
        }
        var catalog = new TaskCompletionSource<SystemFontCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fonts = new SubtitleFontSelectionService(() => catalog.Task);
        var source = new UpdateUiReleaseSource((_, _) => Task.FromResult<UpdateRelease?>(null));
        await using var application = new DesktopApplicationContext(new(environment.DirectoryPath),
            new() { AutoCheckUpdates = true }, fonts, source);
        Window? active = null;
        await using var coordinator = new DesktopStartupCoordinator(window => active = window, () => { }, application);
        try
        {
            coordinator.Start();
            var welcome = coordinator.WelcomeWindow;
            var skeleton = welcome.FindControl<Control>("WelcomeProjectSkeleton");
            var search = welcome.FindControl<TextBox>("ProjectSearchInput");
            Assert.NotNull(skeleton);
            Assert.NotNull(search);
            Assert.Same(welcome, active);
            Assert.True(welcome.IsVisible);
            Assert.Equal(WelcomePhase.INITIALIZING, welcome.ViewModel.Phase);
            Assert.True(skeleton.IsVisible);
            Assert.False(search.IsEffectivelyEnabled);
            Assert.False(welcome.FindControl<TextBlock>("WelcomeEmptyState")!.IsVisible);
            Assert.False(welcome.ViewModel.NewProjectCommand.CanExecute(null));
            Assert.False(application.Initialization.IsCompleted);
            Assert.Equal(0, source.CallCount);

            catalog.TrySetResult(SystemFontCatalog.Empty);
            await coordinator.StartupCompletion;
            await coordinator.AutomaticUpdateCheck;
            Assert.Same(welcome, active);
            Assert.Equal(WelcomePhase.READY, welcome.ViewModel.Phase);
            Assert.False(skeleton.IsVisible);
            Assert.True(search.IsEffectivelyEnabled);
            Assert.Equal(projectPath, Assert.Single(welcome.ViewModel.Projects).Path);
            Assert.Equal(1, source.CallCount);
        }
        finally
        {
            catalog.TrySetResult(SystemFontCatalog.Empty);
            await coordinator.DisposeAsync();
        }
    }

    /// <summary>Exiting the application cancels any pending update requests. No updates will remain active after exiting the application.</summary>
    [AvaloniaFact]
    public async Task ExitingDuringAnAutomaticQueryCancelsItWithoutShowingAnUpdateWindow()
    {
        using var environment = new UiTestEnvironment();
        var result = new TaskCompletionSource<UpdateRelease?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new UpdateUiReleaseSource(async (_, token) =>
        {
            try
            {
                return await result.Task.WaitAsync(token);
            }
            catch (OperationCanceledException)
            {
                canceled.TrySetResult();
                throw;
            }
        });
        await using var application = new DesktopApplicationContext(new(environment.DirectoryPath),
            new() { AutoCheckUpdates = true }, updateReleaseSource: source);
        await application.Initialization;
        await using var coordinator = new DesktopStartupCoordinator(_ => { }, () => { }, application);
        try
        {
            coordinator.Start();
            await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            coordinator.WelcomeWindow.Close();
            await coordinator.Completion;
            await canceled.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            result.TrySetResult(CreateRelease());
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(1, source.CallCount);
            Assert.Empty(coordinator.WelcomeWindow.OwnedWindows);
            Assert.False(coordinator.WelcomeWindow.IsVisible);
            Assert.True(coordinator.AutomaticUpdateCheck.IsCompletedSuccessfully);
        }
        finally
        {
            result.TrySetCanceled();
            await coordinator.DisposeAsync();
        }
    }

    /// <summary>Each time the application is launched, it will automatically query the information once. The welcome window does not display any menu options.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StartupChecksAtMostOnceWithoutAddingMenusToTheWelcomeWindow(bool automatic)
    {
        using var environment = new UiTestEnvironment();
        var source = new UpdateUiReleaseSource((_, _) => Task.FromResult<UpdateRelease?>(null));
        await using var application = new DesktopApplicationContext(new(environment.DirectoryPath),
            new() { AutoCheckUpdates = automatic }, updateReleaseSource: source);
        await application.Initialization;
        await using var coordinator = new DesktopStartupCoordinator(_ => { }, () => { }, application);

        coordinator.Start();
        coordinator.Start();
        await coordinator.AutomaticUpdateCheck;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(automatic ? 1 : 0, source.CallCount);
        Assert.Empty(coordinator.WelcomeWindow.OwnedWindows);
        Assert.Null(NativeMenu.GetMenu(coordinator.WelcomeWindow));
        Assert.Null(coordinator.WelcomeWindow.TitleBar.MenuContent);

        application.UpdatePreferences(current => current with { WindowMenuOnMac = true });
        Dispatcher.UIThread.RunJobs();
        Assert.Null(NativeMenu.GetMenu(coordinator.WelcomeWindow));
        Assert.Null(coordinator.WelcomeWindow.TitleBar.MenuContent);
    }

    /// <summary>When updating requests and waiting for results, the welcome page, modal settings, and new project windows still process mouse and keyboard inputs.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingAutomaticCheckDoesNotBlockWelcomeSettingsOrProjectDialogInput(bool hasUpdate)
    {
        using var environment = new UiTestEnvironment();
        var result = new TaskCompletionSource<UpdateRelease?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new UpdateUiReleaseSource((_, token) => result.Task.WaitAsync(token));
        await using var application = new DesktopApplicationContext(new(environment.DirectoryPath),
            new() { AutoCheckUpdates = true, WindowMenuOnMac = true }, updateReleaseSource: source);
        await application.Initialization;
        var shutdownCount = 0;
        await using var coordinator = new DesktopStartupCoordinator(_ => { }, () => shutdownCount++, application);
        coordinator.Start();
        await coordinator.StartupCompletion;
        await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var welcome = coordinator.WelcomeWindow;

        var search = UiTestActions.Find<TextBox>(welcome, "ProjectSearchInput");
        var point = search.TranslatePoint(new(search.Bounds.Width / 2, search.Bounds.Height / 2), welcome)!.Value;
        welcome.MouseDown(point, MouseButton.Left);
        welcome.MouseUp(point, MouseButton.Left);
        welcome.KeyTextInput("startup input fixture");
        Assert.Equal("startup input fixture", welcome.ViewModel.SearchText);

        UiTestActions.Click(welcome, "WelcomeSettingsButton");
        var settings = Assert.Single(welcome.OwnedWindows.OfType<SettingsWindow>());
        UiTestActions.SelectSettingsPage(settings, SettingsPage.APPEARANCE);
        Assert.True(UiTestActions.Find<ToggleSwitch>(settings, "AutoCheckUpdatesInput").IsChecked);
        settings.Close();
        await welcome.ViewModel.SettingsCommand.ExecutionTask!;

        UiTestActions.Click(welcome, "WelcomeNewProjectButton");
        var create = Assert.Single(welcome.OwnedWindows.OfType<NewProjectDialog>());
        Assert.True(create.IsVisible);
        UiTestActions.Click(create, "CancelButton");
        await welcome.ViewModel.NewProjectCommand.ExecutionTask!;
        Assert.False(welcome.ViewModel.IsBusy);
        Assert.False(coordinator.AutomaticUpdateCheck.IsCompleted);

        UiTestActions.Click(welcome, "WelcomeSettingsButton");
        settings = Assert.Single(welcome.OwnedWindows.OfType<SettingsWindow>());
        result.TrySetResult(hasUpdate ? CreateRelease() : null);
        await coordinator.AutomaticUpdateCheck;
        Dispatcher.UIThread.RunJobs();
        UiTestActions.SelectSettingsPage(settings, SettingsPage.APPEARANCE);
        Assert.True(UiTestActions.Find<ToggleSwitch>(settings, "AutoCheckUpdatesInput").IsChecked);
        settings.Close();
        await welcome.ViewModel.SettingsCommand.ExecutionTask!;
        if (hasUpdate)
        {
            var update = Assert.Single(welcome.OwnedWindows.OfType<UpdateCheckWindow>());
            UiTestActions.Click(update, "UpdateCloseButton");
            Assert.False(update.IsVisible);
        }

        UiTestActions.Click(welcome, "WelcomeNewProjectButton");
        create = Assert.Single(welcome.OwnedWindows.OfType<NewProjectDialog>());
        UiTestActions.Click(create, "CancelButton");
        await welcome.ViewModel.NewProjectCommand.ExecutionTask!;
        Assert.Equal(1, source.CallCount);
        welcome.Close();
        await coordinator.Completion;
        Assert.False(welcome.IsVisible);
        Assert.Equal(1, shutdownCount);
    }

    /// <summary>After disabling automatic updates, the welcome page can still be queried manually, and the unique update information can be displayed.</summary>
    [AvaloniaFact]
    public async Task WelcomeSidebarChecksForUpdatesManuallyWithAutomaticChecksOff()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        var result = new TaskCompletionSource<UpdateRelease?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new UpdateUiReleaseSource((_, token) => result.Task.WaitAsync(token));
        await using var application = new DesktopApplicationContext(new(environment.DirectoryPath),
            new() { AutoCheckUpdates = false, UpdateChannel = UpdateChannel.STABLE }, updateReleaseSource: source);
        await using var coordinator = new DesktopStartupCoordinator(_ => { }, () => { }, application);
        coordinator.Start();
        await coordinator.StartupCompletion;
        await coordinator.AutomaticUpdateCheck;
        var welcome = coordinator.WelcomeWindow;
        Assert.Equal(0, source.CallCount);

        try
        {
            UiTestActions.Click(welcome, "WelcomeCheckUpdatesButton");
            await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.True(welcome.ViewModel.CanInteract);
            Assert.True(UiTestActions.Find<Button>(welcome, "WelcomeAboutButton").IsEffectivelyEnabled);
            result.TrySetResult(null);
            await welcome.ViewModel.CheckUpdatesCommand.ExecutionTask!;
            await WaitUntilAsync(() => welcome.OwnedWindows.OfType<UpdateCheckWindow>().Any());
            var update = Assert.Single(welcome.OwnedWindows.OfType<UpdateCheckWindow>());
            Assert.Equal(Localization.Get("Updates.NoStableRelease"), update.ViewModel.Message);

            UiTestActions.Click(welcome, "WelcomeCheckUpdatesButton");
            Assert.Same(update, Assert.Single(welcome.OwnedWindows.OfType<UpdateCheckWindow>()));
            Assert.Equal(1, source.CallCount);
        }
        finally
        {
            result.TrySetResult(null);
        }
    }

    /// <summary>The non-modal update notification on the welcome page allows you to continue working on the project. The workbench can be used to review the same release again.</summary>
    [AvaloniaFact]
    public async Task WelcomeUpdateWindowDoesNotPreventCreatingAProjectAndWorkbenchCanReopenIt()
    {
        using var environment = new UiTestEnvironment();
        var release = CreateRelease();
        var source = new UpdateUiReleaseSource((_, _) => Task.FromResult<UpdateRelease?>(release));
        await using var application = new DesktopApplicationContext(new(environment.DirectoryPath),
            new()
            {
                AutoCheckUpdates = true,
                Projects = new() { WorkspaceRoot = environment.DirectoryPath }
            }, updateReleaseSource: source);
        await application.Initialization;
        var request = new ProjectCreationRequest("Update project fixture", environment.DirectoryPath);
        var dialogs = new StartupTestDialogService { NewProjectRequest = request };
        await using var coordinator = new DesktopStartupCoordinator(_ => { }, () => { }, application, dialogs: dialogs);

        coordinator.Start();
        await coordinator.StartupCompletion;
        await coordinator.AutomaticUpdateCheck;
        await WaitUntilAsync(() => coordinator.WelcomeWindow.OwnedWindows.OfType<UpdateCheckWindow>().Any());
        var welcomeUpdate = Assert.Single(coordinator.WelcomeWindow.OwnedWindows.OfType<UpdateCheckWindow>());
        Assert.True(welcomeUpdate.IsVisible);
        Assert.True(coordinator.WelcomeWindow.ViewModel.NewProjectCommand.CanExecute(null));

        await coordinator.WelcomeWindow.ViewModel.NewProjectCommand.ExecuteAsync(null);
        var main = Assert.IsType<MainWindow>(coordinator.MainWindow);
        Assert.True(main.IsVisible);
        Assert.False(coordinator.WelcomeWindow.IsVisible);
        Assert.False(welcomeUpdate.IsVisible);
        Assert.Equal(ProjectCreationService.GetProjectPath(request), main.Session.ProjectPath);
        Assert.Equal(1, dialogs.NewProjectCount);
        Assert.Equal(1, source.CallCount);

        var manual = GetHelpUpdateCommand(main);
        Assert.True(manual.CanExecute(null));
        await manual.ExecuteAsync(null);
        await WaitUntilAsync(() => main.OwnedWindows.OfType<UpdateCheckWindow>().Any());
        var workbenchUpdate = Assert.Single(main.OwnedWindows.OfType<UpdateCheckWindow>());
        Assert.True(workbenchUpdate.IsVisible);
        Assert.NotSame(welcomeUpdate, workbenchUpdate);
        Assert.Contains(workbenchUpdate, main.WindowRegistry.Windows);
        Assert.Equal(release.ReleaseNotesMarkdown, workbenchUpdate.ViewModel.ReleaseNotesMarkdown);
        Assert.Equal(1, source.CallCount);
        await coordinator.DisposeAsync();
        Assert.False(workbenchUpdate.IsVisible);
    }

    private static IAsyncRelayCommand GetHelpUpdateCommand(MainWindow owner)
    {
        var root = Assert.IsType<NativeMenu>(NativeMenu.GetMenu(owner));
        var help = Assert.Single(root.Items.OfType<NativeMenuItem>(), item => item.Header == Localization.Get("Workbench.Help"));
        var update = Assert.Single(help.Menu!.Items.OfType<NativeMenuItem>(),
            item => item.Header == Localization.Get("Settings.CHECK_UPDATES"));
        return Assert.IsAssignableFrom<IAsyncRelayCommand>(update.Command);
    }

    private static UpdateRelease CreateRelease()
    {
        return new(new(2099, 1, 2, 3), "v2099.1.2.3", "Update fixture", "# Update fixture\n\nRelease notes.",
            new("https://github.com/Yohuke-no-Symphony/Aegisub-NEXT/releases/tag/v2099.1.2.3"));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Dispatcher.UIThread.RunJobs();
            Assert.True(DateTime.UtcNow < deadline, "The update notification did not appear after the UI scheduling in the corresponding window was completed.");
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
        Dispatcher.UIThread.RunJobs();
    }
}
