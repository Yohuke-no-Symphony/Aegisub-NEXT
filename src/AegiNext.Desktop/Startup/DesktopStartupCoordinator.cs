using AegiNext.Application;
using AegiNext.Desktop.EffectLibrary;
using AegiNext.Desktop.EffectDesigner;
using System.Windows.Input;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Menus;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Styling;
using AegiNext.Desktop.Updates;
using AegiNext.Desktop.Views;
using AegiNext.Desktop.Windowing;
using AegiNext.Desktop.Workspace;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Startup;

internal sealed partial class DesktopStartupCoordinator : IAsyncDisposable
{
    private readonly Action<Window> setMainWindow;
    private readonly Action shutdown;
    private readonly DesktopApplicationContext context;
    private readonly WorkbenchWindowSizeMemory windowSizes;
    private readonly SettingsWindowCoordinator settings;
    private readonly EffectLibraryWindowCoordinator effectLibrary;
    private readonly EffectDesignerWindowCoordinator designer;
    private readonly UpdateWindowCoordinator updates;
    private readonly IWorkbenchDialogService dialogs;
    private readonly Func<IWorkbenchDialogService, DesktopApplicationContext, WorkbenchSession> sessionFactory;
    private readonly CancellationTokenSource cancellation = new();
    private readonly HashSet<Key> pressedKeys = [];
    private readonly WorkbenchMenuCatalog menuCatalog;
    private readonly WorkbenchApplicationMenu? applicationMenu;
    private readonly Dictionary<string, Bitmap> applicationIcons = new(StringComparer.Ordinal);
    private readonly RelayCommand exitCommand;
    private readonly RelayCommand unavailableCommand = new(() => { }, () => false);
    private ShortcutRouter shortcuts;
    private Window activeWindow;
    private Task operation = Task.CompletedTask;
    private Task? disposeTask;
    private Task? shutdownTask;
    private Task? automaticUpdateCheck;
    private bool started;
    private bool closing;
    private bool allowWelcomeClose;
    private readonly IClassicDesktopStyleApplicationLifetime? desktopLifetime;

    internal DesktopStartupCoordinator(IClassicDesktopStyleApplicationLifetime desktop, DesktopApplicationContext? context = null)
        : this(window => desktop.MainWindow = window, () => desktop.Shutdown(), context)
    {
        desktopLifetime = desktop;
        desktop.ShutdownRequested += OnShutdownRequested;
    }

    internal DesktopStartupCoordinator(Action<Window> setMainWindow, Action shutdown,
        DesktopApplicationContext? context = null,
        Func<IWorkbenchDialogService, DesktopApplicationContext, WorkbenchSession>? sessionFactory = null,
        IWorkbenchDialogService? dialogs = null)
    {
        this.setMainWindow = setMainWindow;
        this.shutdown = shutdown;
        this.context = context ?? new();
        windowSizes = new(this.context.PreferencesStore.DirectoryPath);
        this.sessionFactory = sessionFactory ?? ((service, applicationContext) => new(service, applicationContext: applicationContext));
        settings = new(this.context, requestApplicationExit: RequestApplicationExit);
        designer = new(this.context);
        effectLibrary = new(this.context) { CopyToDesignerAsync = OpenDesignerAsync };
        updates = new(this.context.Updates, () => this.context.Preferences);
        var viewModel = new WelcomeViewModel(this.context.RecentProjects,
            () => BeginOpen(true, null, interactive: true), path => BeginOpen(false, path, interactive: true),
            OpenSettingsAsync, OpenEffectLibraryAsync,
            OpenAbout, updates.CheckManuallyAsync, () => OpenDesignerAsync())
        {
            Phase = WelcomePhase.INITIALIZING
        };
        WelcomeWindow = new(viewModel);
        activeWindow = WelcomeWindow;
        this.dialogs = dialogs ?? new WindowWorkbenchDialogService(() => activeWindow,
            registerWindow: RegisterAuxiliaryWindow);
        shortcuts = new(this.context.Preferences.ShortcutBindings);
        exitCommand = new(RequestApplicationExit);
        menuCatalog = new(GetWelcomeCommand);
        menuCatalog.Update(this.context.Preferences);
        if (OperatingSystem.IsMacOS() && Avalonia.Application.Current is { } application)
        {
            applicationMenu = new(application, menuCatalog, GetApplicationIcon);
        }
        this.context.PreferencesChanged += OnPreferencesChanged;
        this.context.ErrorChanged += OnApplicationError;
        Localization.LanguageChanged += OnLanguageChanged;
        WelcomeWindow.Closing += OnWelcomeClosing;
        WelcomeWindow.Activated += OnWelcomeActivated;
        WelcomeWindow.Deactivated += OnDeactivated;
        WelcomeWindow.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        WelcomeWindow.AddHandler(InputElement.KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
    }

    internal WelcomeWindow WelcomeWindow { get; }
    internal MainWindow? MainWindow { get; private set; }
    internal DesktopApplicationContext ApplicationContext => context;
    internal Task Completion => disposeTask ?? operation;
    internal Task StartupCompletion { get; private set; } = Task.CompletedTask;
    internal Task AutomaticUpdateCheck => automaticUpdateCheck ?? Task.CompletedTask;
    private AboutWindow? WelcomeAboutWindow => WelcomeWindow.OwnedWindows.OfType<AboutWindow>().FirstOrDefault();

    private Bitmap GetApplicationIcon(string key)
    {
        if (!applicationIcons.TryGetValue(key, out var icon))
        {
            icon = WorkbenchIcon.CreateNative(key);
            applicationIcons.Add(key, icon);
        }
        return icon;
    }

    internal void Start(ProjectWindowStartRequest? request = null)
    {
        if (started || closing)
        {
            return;
        }
        started = true;
        setMainWindow(WelcomeWindow);
        WelcomeWindow.Show();
        updates.SetOwner(WelcomeWindow);
        StartupCompletion = CompleteStartupAsync(request);
        automaticUpdateCheck = CheckForUpdatesAfterInitializationAsync();
    }

    private async Task CompleteStartupAsync(ProjectWindowStartRequest? request)
    {
        try
        {
            await context.Initialization.WaitAsync(cancellation.Token);
        }
        catch (OperationCanceledException) when (closing)
        {
            return;
        }
        if (closing)
        {
            return;
        }

        WelcomeWindow.ViewModel.RefreshProjects();
        WelcomeWindow.ViewModel.Phase = WelcomePhase.READY;
        ShowApplicationError();
        if (desktopLifetime is not null)
        {
            StartMcpAutomation();
        }
        if (request is not null)
        {
            _ = OpenStartupProjectAsync(request);
        }
    }

    private async Task CheckForUpdatesAfterInitializationAsync()
    {
        try
        {
            await StartupCompletion.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
            if (!closing && StartupCompletion.IsCompletedSuccessfully)
            {
                await updates.CheckAutomaticallyAsync(new(context.PreferencesStore.DirectoryPath), cancellation.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private Task<ProjectOpenResult> BeginOpen(bool create, string? path, ProjectCreationRequest? creation = null,
        ProjectOpenOptions? options = null, CancellationToken cancellationToken = default, bool interactive = false)
    {
        if (closing || cancellationToken.IsCancellationRequested || MainWindow is not null || WelcomeWindow.ViewModel.IsBusy ||
            HasBlockingWelcomeWindow())
        {
            return Task.FromResult(new ProjectOpenResult(ProjectOpenStatus.CANCELLED));
        }
        WelcomeWindow.ViewModel.Phase = WelcomePhase.WAITING_FOR_INPUT;
        WelcomeWindow.ViewModel.Error = null;
        updates.BeginOwnerTransition();
        var preparation = PrepareAsync(create, path, creation, options, cancellationToken, interactive);
        operation = preparation;
        return preparation;
    }

    private async Task<ProjectOpenResult> PrepareAsync(bool create, string? path, ProjectCreationRequest? creation,
        ProjectOpenOptions? options, CancellationToken cancellationToken, bool interactive)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, cancellation.Token);
        var cancellationTokenForOpen = lifetime.Token;
        WorkbenchSession? candidate = null;
        MainWindow? pendingWindow = null;
        string? interactiveFailure = null;
        try
        {
            if (effectLibrary.Window is { } library)
            {
                library.Close();
                await library.CloseCompletion;
                if (library.IsVisible)
                {
                    return new(ProjectOpenStatus.CANCELLED);
                }
                await effectLibrary.TransferCompletion;
                await effectLibrary.DisposalCompletion;
                await effectLibrary.DeletionCompletion;
            }
            if (!await designer.CloseAsync())
            {
                return new(ProjectOpenStatus.CANCELLED);
            }
            ProjectOpenResult? result = null;
            if (creation is not null)
            {
                await EnterProjectLoadingAsync(WelcomePhase.CREATING_PROJECT, cancellationTokenForOpen);
                candidate = CreateOpeningSession();
                result = await candidate.CreateProjectFromMcpAsync(creation, 0, cancellationTokenForOpen);
            }
            else if (create)
            {
                var created = await dialogs.ShowNewProjectAsync(context.Preferences.Projects.WorkspaceRoot,
                    async (request, token) =>
                    {
                        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, cancellationTokenForOpen);
                        WorkbenchSession? trial = null;
                        try
                        {
                            await EnterProjectLoadingAsync(WelcomePhase.CREATING_PROJECT, linked.Token);
                            trial = CreateOpeningSession();
                            var attempt = await trial.CreateProjectFromDialogAsync(request, linked.Token);
                            if (attempt.Status == ProjectOpenStatus.OPENED)
                            {
                                candidate = trial;
                                result = attempt;
                                trial = null;
                            }
                            else
                            {
                                linked.Token.ThrowIfCancellationRequested();
                            }
                            return attempt;
                        }
                        finally
                        {
                            if (candidate is null)
                            {
                                WelcomeWindow.ViewModel.Phase = WelcomePhase.WAITING_FOR_INPUT;
                            }
                            if (trial is not null)
                            {
                                await trial.DisposeAsync();
                            }
                        }
                    }, cancellationTokenForOpen);
                if (!created || candidate is null || result is null)
                {
                    return new(ProjectOpenStatus.CANCELLED);
                }
            }
            else
            {
                if (path is null)
                {
                    path = await dialogs.OpenFileAsync("OpenProject", "Projects", ["*.aeginext"]);
                    if (path is null)
                    {
                        return new(ProjectOpenStatus.CANCELLED);
                    }
                }
                await EnterProjectLoadingAsync(WelcomePhase.OPENING_PROJECT, cancellationTokenForOpen);
                candidate = CreateOpeningSession();
                result = options is { } supplied
                    ? await candidate.OpenProjectFromMcpAsync(path, supplied, cancellationTokenForOpen)
                    : await candidate.OpenProjectAsync(path, cancellationTokenForOpen);
            }
            if (result.Status != ProjectOpenStatus.OPENED)
            {
                if (interactive)
                {
                    interactiveFailure = result.Error?.Message;
                }
                else
                {
                    WelcomeWindow.ViewModel.Error = result.Error?.Message;
                }
                return result;
            }
            foreach (var diagnostic in result.Diagnostics)
            {
                candidate.ShowError(diagnostic);
            }
            cancellation.Token.ThrowIfCancellationRequested();
            var window = new MainWindow(candidate, updates);
            pendingWindow = window;
            MainWindow = window;
            activeWindow = window;
            window.Closed += OnMainWindowClosed;
            setMainWindow(window);
            window.Show();
            candidate = null;
            pendingWindow = null;
            WelcomeAboutWindow?.Close();
            WelcomeWindow.Hide();
            ProjectSessionChanged?.Invoke(this, EventArgs.Empty);
            return result;
        }
        catch (OperationCanceledException)
        {
            return new(ProjectOpenStatus.CANCELLED);
        }
        catch (Exception error)
        {
            if (!closing)
            {
                var message = create && candidate?.ProjectPath is { } createdPath
                    ? Localization.Format("Workbench.NewProjectActivationFailed", createdPath, error.Message)
                    : error.Message;
                if (interactive)
                {
                    interactiveFailure = message;
                }
                else
                {
                    WelcomeWindow.ViewModel.Error = message;
                }
            }
            return new(ProjectOpenStatus.FAILED, error);
        }
        finally
        {
            try
            {
                if (pendingWindow is not null)
                {
                    await RestoreWelcomeAfterFailedHandoffAsync(pendingWindow);
                }
                else if (candidate is not null)
                {
                    await candidate.DisposeAsync();
                }
            }
            finally
            {
                WelcomeWindow.ViewModel.Phase = WelcomePhase.READY;
                if (!closing)
                {
                    updates.SetOwner(activeWindow, MainWindow is { } main ? main.WindowRegistry.RegisterAuxiliary : null);
                }
            }
            if (!closing && !cancellationTokenForOpen.IsCancellationRequested && interactiveFailure is not null)
            {
                try
                {
                    await dialogs.ShowOperationErrorAsync(create ? "Workbench.NewProject" : "Workbench.OpenProject",
                        interactiveFailure, cancellationTokenForOpen);
                }
                catch (OperationCanceledException) when (cancellationTokenForOpen.IsCancellationRequested)
                {
                }
            }
        }
    }

    private async Task RestoreWelcomeAfterFailedHandoffAsync(MainWindow window)
    {
        window.Closed -= OnMainWindowClosed;
        try
        {
            await window.DisposeAsync();
        }
        finally
        {
            MainWindow = null;
            activeWindow = WelcomeWindow;
            window.Close();
            setMainWindow(WelcomeWindow);
        }
    }

    private async Task EnterProjectLoadingAsync(WelcomePhase phase, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        WelcomeWindow.ViewModel.Phase = phase;
        await Dispatcher.Yield(DispatcherPriority.Background);
        cancellationToken.ThrowIfCancellationRequested();
    }

    private async Task OpenSettingsAsync()
    {
        if (closing)
        {
            return;
        }
        if (MainWindow is { } window)
        {
            await window.Session.RequestSettingsAsync();
            return;
        }
        await settings.OpenAsync(WelcomeWindow, modal: true);
    }

    private async Task OpenDesignerAsync(string? source = null, string? name = null)
    {
        await context.Initialization;
        if (!closing && !WelcomeWindow.ViewModel.IsBusy && MainWindow is null)
        {
            await designer.OpenAsync(WelcomeWindow, source, name);
        }
    }

    private async Task OpenEffectLibraryAsync(EffectLibraryPage page)
    {
        if (closing)
        {
            return;
        }
        if (MainWindow is { } window)
        {
            await window.Session.RequestEffectLibraryAsync(page);
            return;
        }
        await context.Initialization;
        if (!closing)
        {
            await effectLibrary.OpenAsync(WelcomeWindow, page: page);
        }
    }

    private void RegisterAuxiliaryWindow(Window window)
    {
        MainWindow?.WindowRegistry.RegisterAuxiliary(window);
    }

    private void OpenAbout()
    {
        if (closing || !WelcomeWindow.IsVisible)
        {
            return;
        }
        if (WelcomeAboutWindow is { } existing)
        {
            existing.Activate();
            return;
        }

        var window = new AboutWindow();
        var chrome = WindowChrome.Attach(window, window.TitleBar);
        window.Closed += (_, _) => chrome.Dispose();
        window.Show(WelcomeWindow);
    }

    private bool HasBlockingWelcomeWindow() => WelcomeWindow.OwnedWindows.Any(window =>
        window.IsVisible && window is not (UpdateCheckWindow or EffectLibraryWindow or EffectDesignerWindow or AboutWindow));

    private ICommand GetWelcomeCommand(WorkbenchCommand command) => command switch
    {
        WorkbenchCommand.NEW_PROJECT => WelcomeWindow.ViewModel.NewProjectCommand,
        WorkbenchCommand.OPEN_PROJECT => WelcomeWindow.ViewModel.OpenProjectCommand,
        WorkbenchCommand.OPEN_SETTINGS => WelcomeWindow.ViewModel.SettingsCommand,
        WorkbenchCommand.OPEN_ABOUT => WelcomeWindow.ViewModel.AboutCommand,
        WorkbenchCommand.CHECK_UPDATES => WelcomeWindow.ViewModel.CheckUpdatesCommand,
        WorkbenchCommand.OPEN_EFFECT_DESIGNER => WelcomeWindow.ViewModel.EffectDesignerCommand,
        WorkbenchCommand.OPEN_STYLE_LIBRARY => WelcomeWindow.ViewModel.StyleLibraryCommand,
        WorkbenchCommand.OPEN_EFFECT_SCRIPT_LIBRARY => WelcomeWindow.ViewModel.EffectScriptsCommand,
        WorkbenchCommand.OPEN_VOICE_LIBRARY => WelcomeWindow.ViewModel.VoiceLibraryCommand,
        WorkbenchCommand.OPEN_EXPORT_PRESET_LIBRARY => WelcomeWindow.ViewModel.ExportPresetLibraryCommand,
        WorkbenchCommand.OPEN_EFFECT_LIBRARY_TRANSFER => WelcomeWindow.ViewModel.EffectLibraryTransferCommand,
        WorkbenchCommand.EXIT => exitCommand,
        _ => unavailableCommand
    };

    private void OnPreferencesChanged(object? sender, EventArgs e)
    {
        shortcuts = new(context.Preferences.ShortcutBindings);
        menuCatalog.Update(context.Preferences);
        updates.UpdatePreferences();
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => menuCatalog.RefreshLanguage();

    private void OnApplicationError(object? sender, EventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            ShowApplicationError();
        }
        else
        {
            Dispatcher.UIThread.Post(ShowApplicationError);
        }
    }

    private void ShowApplicationError()
    {
        if (!closing && MainWindow is null && !WelcomeWindow.ViewModel.IsInitializing && context.LastError is { } error)
        {
            WelcomeWindow.ViewModel.Error = error.Message;
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || closing || HasBlockingWelcomeWindow() ||
            WelcomeWindow.GetVisualDescendants().OfType<Control>().Any(control =>
                control.ContextMenu?.IsOpen == true || control.ContextFlyout?.IsOpen == true ||
                control is Popup { IsOpen: true } || control is MenuBase { IsOpen: true }))
        {
            return;
        }
        var isTextInput = e.Source is Avalonia.Visual visual &&
            visual.GetSelfAndVisualAncestors().Any(item => item is TextBox);
        if (shortcuts.TryResolve(e.Key, e.KeyModifiers, isTextInput, out var command))
        {
            var action = GetWelcomeCommand(command);
            if (action.CanExecute(null))
            {
                if (pressedKeys.Add(e.Key))
                {
                    action.Execute(null);
                }
                e.Handled = true;
            }
        }
    }

    private void OnDeactivated(object? sender, EventArgs e) => pressedKeys.Clear();

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (pressedKeys.Remove(e.Key))
        {
            e.Handled = true;
        }
    }

    private void OnWelcomeClosing(object? sender, WindowClosingEventArgs e)
    {
        if (!allowWelcomeClose)
        {
            e.Cancel = true;
            RequestApplicationExit();
        }
    }

    private void OnWelcomeActivated(object? sender, EventArgs e)
    {
        if (!closing && !WelcomeWindow.ViewModel.IsInitializing)
        {
            context.RecentProjects.RefreshFromStorage();
        }
    }

    private void OnMainWindowClosed(object? sender, EventArgs e)
    {
        if (sender is not MainWindow window || !ReferenceEquals(window, MainWindow))
        {
            return;
        }

        window.Closed -= OnMainWindowClosed;
        updates.ReleaseOwner(window);
        MainWindow = null;
        ProjectSessionChanged?.Invoke(this, EventArgs.Empty);
        if (window.IsApplicationExitRequested)
        {
            _ = RequestShutdownAsync();
            return;
        }

        activeWindow = WelcomeWindow;
        setMainWindow(WelcomeWindow);
        pressedKeys.Clear();
        WelcomeWindow.ViewModel.RefreshAvailability();
        WelcomeWindow.ViewModel.Error = null;
        WelcomeWindow.Show();
        WelcomeWindow.Activate();
        updates.SetOwner(WelcomeWindow);
    }

    private void RequestApplicationExit()
    {
        if (closing)
        {
            return;
        }
        if (MainWindow is { } window)
        {
            window.RequestApplicationExit();
        }
        else
        {
            _ = RequestShutdownAsync();
        }
    }

    private void OnShutdownRequested(object? sender, ShutdownRequestedEventArgs e)
    {
        e.Cancel = true;
        if (!closing)
        {
            if (MainWindow is { } window)
            {
                window.RequestApplicationExit();
            }
            else
            {
                WelcomeWindow.Close();
            }
        }
    }

    private async Task RequestShutdownAsync()
    {
        if (shutdownTask is not null)
        {
            await shutdownTask;
            return;
        }
        if (effectLibrary.Window is { } library)
        {
            library.Close();
            await library.CloseCompletion;
            if (library.IsVisible)
            {
                return;
            }
        }
        if (!await designer.CloseAsync())
        {
            return;
        }
        shutdownTask ??= ShutdownCoreAsync();
        await shutdownTask;
    }

    private async Task ShutdownCoreAsync()
    {
        await DisposeAsync();
        shutdown();
    }

    public ValueTask DisposeAsync()
    {
        if (disposeTask is not null)
        {
            return new(disposeTask);
        }
        closing = true;
        cancellation.Cancel();
        disposeTask ??= DisposeCoreAsync();
        return new(disposeTask);
    }

    private async Task DisposeCoreAsync()
    {
        await DisposeMcpAutomationAsync();
        updates.Dispose();
        await context.Updates.DisposeAsync();
        if (automaticUpdateCheck is { } updateCheck)
        {
            await updateCheck;
        }
        await designer.DisposeAsync();
        effectLibrary.Dispose();
        await effectLibrary.TransferCompletion;
        await effectLibrary.DisposalCompletion;
        await effectLibrary.DeletionCompletion;
        settings.Dispose();
        await Task.WhenAll(settings.TransferCompletion, settings.DisposalCompletion);
        await operation;
        if (desktopLifetime is { } lifetime)
        {
            lifetime.ShutdownRequested -= OnShutdownRequested;
        }
        context.PreferencesChanged -= OnPreferencesChanged;
        context.ErrorChanged -= OnApplicationError;
        Localization.LanguageChanged -= OnLanguageChanged;
        applicationMenu?.Dispose();
        foreach (var icon in applicationIcons.Values)
        {
            icon.Dispose();
        }
        applicationIcons.Clear();
        if (MainWindow is { } window)
        {
            window.Closed -= OnMainWindowClosed;
            await window.DisposeAsync();
            window.Close();
            MainWindow = null;
        }
        WelcomeWindow.Closing -= OnWelcomeClosing;
        WelcomeWindow.Activated -= OnWelcomeActivated;
        WelcomeWindow.Deactivated -= OnDeactivated;
        WelcomeWindow.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
        WelcomeWindow.RemoveHandler(InputElement.KeyUpEvent, OnKeyUp);
        allowWelcomeClose = true;
        WelcomeWindow.Close();
        windowSizes.Dispose();
        await context.DisposeAsync();
        cancellation.Dispose();
    }
}
