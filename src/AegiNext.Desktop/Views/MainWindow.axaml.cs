using AegiNext.Desktop.EffectLibrary;
using AegiNext.Desktop.EffectDesigner;
using AegiNext.Desktop.I18n;
using System.ComponentModel;
using System.Windows.Input;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Controllers;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.Layouts;
using AegiNext.Desktop.Menus;
using AegiNext.Desktop.Panels;
using AegiNext.Desktop.Panels.DrawingTools;
using AegiNext.Desktop.Panels.Preview;
using AegiNext.Desktop.Panels.VideoInfo;
using AegiNext.Desktop.Panels.Timeline;
using AegiNext.Desktop.Panels.SpeechAnalysis;
using AegiNext.Desktop.Panels.Subtitles;
using AegiNext.Desktop.Panels.SubtitleDetails;
using AegiNext.Desktop.Panels.Styles;
using AegiNext.Desktop.Panels.Effects;
using AegiNext.Desktop.Panels.EffectPresets;
using AegiNext.Desktop.Panels.Masks;
using AegiNext.Desktop.Panels.Export;
using AegiNext.Desktop.Panels.Log;
using AegiNext.Desktop.Panels.Assets;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Updates;
using AegiNext.Desktop.Windowing;
using AegiNext.Desktop.Workspace;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.OpenGL;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Views;

/// <summary>The main window that composes the fixed function panel, the window host, and the workbench session.</summary>
public sealed partial class MainWindow : Window, IAsyncDisposable
{
    private readonly DispatcherTimer clockTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly WorkbenchMenuCatalog menuCatalog;
    private readonly WorkbenchWindowRegistry windowRegistry;
    private readonly Dictionary<string, Control> panels;
    private readonly ContentControl workspaceHost;
    private readonly WorkbenchLayoutController layouts;
    private readonly Dictionary<string, ICommand> presetCommands = new(StringComparer.Ordinal);
    private readonly Dictionary<Window, string> floatingTitles = [];
    private bool closing;
    private bool closeCompleted;
    private Task? disposeTask;
    private Task? closeOperation;
    private readonly SettingsWindowCoordinator settingsCoordinator;
    private readonly EffectLibraryWindowCoordinator effectLibraryCoordinator;
    private readonly EffectDesignerWindowCoordinator designer;
    private readonly UpdateWindowCoordinator updates;
    private readonly bool ownsUpdates;
    private SettingsWindow? settingsWindow => settingsCoordinator.Window;
    internal EffectLibraryWindow? EffectLibraryWindow => effectLibraryCoordinator.Window;

    /// <summary>Create unique workbench sessions and fixed-length lifecycle panels through explicit root composition.</summary>
    public MainWindow() : this((Func<Action<VideoPreviewUpdate>, VideoPreviewController>?)null)
    {
    }

    internal MainWindow(Func<Action<VideoPreviewUpdate>, VideoPreviewController>? controllerFactory)
        : this(controllerFactory, null)
    {
    }

    internal MainWindow(WorkbenchSession preparedSession, UpdateWindowCoordinator? updates = null) : this(null, preparedSession, updates)
    {
    }

    private MainWindow(Func<Action<VideoPreviewUpdate>, VideoPreviewController>? controllerFactory,
        WorkbenchSession? preparedSession, UpdateWindowCoordinator? updates = null)
    {
        if (preparedSession is not null &&
            (preparedSession.ProjectPath is not { } projectPath || !File.Exists(projectPath)))
        {
            throw new InvalidOperationException("You must first save or open the project file before accessing the main interface.");
        }

        WorkbenchStartupPreferences? startup = null;
        AvaloniaXamlLoader.Load(this);
        Session = preparedSession ?? WorkbenchCompositionRoot.Create(new WindowWorkbenchDialogService(this,
            registerWindow: RegisterAuxiliaryWindow), controllerFactory, startup: startup);
        ViewModel = Session.ViewModel;
        DataContext = ViewModel;
        InitializeTaskCenter(Session.ApplicationContext.Tasks);
        panels = new(StringComparer.Ordinal)
        {
            ["preview"] = new PreviewPanelView(ViewModel.Preview, Session),
            [WorkbenchPanelIds.VIDEO_INFO] = new VideoInfoPanelView(ViewModel.VideoInfo),
            ["timeline"] = new TimelinePanelView(ViewModel.Timeline, Session, FocusContinuedSubtitleInput),
            [WorkbenchPanelIds.SPEECH_ANALYSIS] = new SpeechAnalysisPanelView(Session, this, RegisterAuxiliaryWindow),
            ["subtitles"] = new SubtitlesPanelView(ViewModel.Subtitles, Session),
            [WorkbenchPanelIds.ASSETS] = new AssetsPanelView(ViewModel.Assets, Session),
            [WorkbenchPanelIds.DRAWING_TOOLS] = new DrawingToolsPanelView(ViewModel.DrawingTools),
            ["styles"] = new StylesPanelView(ViewModel.Styles, Session),
            ["effects"] = new EffectsPanelView(ViewModel.Effects, Session),
            [WorkbenchPanelIds.EFFECT_PRESETS] = new EffectPresetsPanelView(ViewModel.EffectPresets, Session),
            [WorkbenchPanelIds.MASKS] = new MaskPanelView(ViewModel.Masks, Session),
            ["export"] = new ExportPanelView(ViewModel.Export),
            [WorkbenchPanelIds.SUBTITLE_DETAILS] = new SubtitleDetailsPanelView(Session),
            [WorkbenchPanelIds.LOG] = new LogPanelView(ViewModel.Log, Session.Journal, () => Session.IsClosing)
        };
        workspaceHost = this.FindControl<ContentControl>("WorkspaceHost")!;
        menuCatalog = new(ViewModel.GetCommand);
        windowRegistry = new(menuCatalog, Session.InvalidateTimingSession, ViewModel.CancelGestures,
            includeApplicationMenu: preparedSession is null);
        WindowWorkbenchDialogService.AttachColorPicker(this, Session.ApplicationContext.ColorPalette, RegisterAuxiliaryWindow);
        windowRegistry.Register(this, () => ViewModel.Title, this.FindControl<WindowTitleBar>("TitleBar")!,
            WorkbenchWindowRole.MAIN);
        ownsUpdates = updates is null;
        this.updates = updates ?? new(Session.ApplicationContext.Updates, () => Session.Preferences);
        if (ownsUpdates)
        {
            Opened += OnUpdateOwnerOpened;
        }
        layouts = new(this, panels, Session.PreferencesStore.DirectoryPath, ViewModel.TryCommitDrafts,
            ViewModel.CancelGestures, RegisterWorkspaceWindow, Session.ApplicationContext.Tasks,
            Session.ApplicationContext.InitialLayout, showVideoInfo: ViewModel.GetCommand(WorkbenchCommand.VIEW_VIDEO_INFO));
        settingsCoordinator = new(Session.ApplicationContext, captureLayout: layouts.CaptureFile,
            requestApplicationExit: RequestApplicationExit);
        designer = new(Session.ApplicationContext, Session, windowRegistry);
        Session.PrepareProjectReplacementAsync = designer.CloseAsync;
        effectLibraryCoordinator = new(Session.ApplicationContext) { CopyToDesignerAsync = OpenDesignerAsync };
        effectLibraryCoordinator.EffectScriptErrorReported += RevealEffectScriptError;
        workspaceHost.Content = layouts.Host;
        layouts.Changed += OnLayoutChanged;
        layouts.Error += OnLayoutError;
        layouts.FloatingWindowTitleChanged += OnFloatingWindowTitleChanged;
        ViewModel.HostCommandHandler = HandleHostCommandAsync;
        ViewModel.ContextCommandAvailability = command => command == WorkbenchCommand.MERGE_SUBTITLE
            ? windowRegistry.GetFocusCommandAvailability(command) : null;
        ViewModel.TryExecuteContextCommand = command => command == WorkbenchCommand.MERGE_SUBTITLE &&
            windowRegistry.TryExecuteContextCommand(command);
        windowRegistry.FocusCommandContextChanged += OnFocusCommandContextChanged;
        ViewModel.PropertyChanged += OnViewModelChanged;
        ViewModel.Log.PropertyChanged += OnLogChanged;
        ViewModel.DraftErrorFocusRequested += OnDraftErrorFocusRequested;
        ViewModel.PanelActivationRequested += OnPanelActivationRequested;
        Session.PreferencesChanged += OnPreferencesChanged;
        clockTimer.Tick += (_, _) => Session.TickPlaybackClock();
        Opened += (_, _) => clockTimer.Start();
        Opened += InitializePreviewGraphics;
        Closed += (_, _) => clockTimer.Stop();
        ApplyWindowPreferences();
        RefreshLayoutMenu();
        RefreshPanelAvailability();
        RefreshLogIndicator();
        if (layouts.LastError is { } layoutError)
        {
            Session.ShowError(new InvalidOperationException(layoutError));
        }
    }

    internal WorkbenchSession Session { get; }
    internal WorkbenchViewModel ViewModel { get; }
    internal IReadOnlyDictionary<string, Control> Panels => panels;
    internal WorkbenchLayoutController Layouts => layouts;
    internal WorkbenchWindowRegistry WindowRegistry => windowRegistry;
    internal ProjectDocument DocumentSnapshot => Session.DocumentSnapshot;
    internal bool IsApplicationExitRequested { get; private set; }

    private async void InitializePreviewGraphics(object? sender, EventArgs args)
    {
        try
        {
            var compositor = ElementComposition.GetElementVisual(this)?.Compositor;
            if (compositor is not null &&
                await compositor.TryGetRenderInterfaceFeature(typeof(IOpenGlTextureSharingRenderInterfaceContextFeature))
                    is IOpenGlTextureSharingRenderInterfaceContextFeature graphics &&
                !closing && disposeTask is null)
            {
                Session.ConfigurePreviewGraphics(graphics);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or Avalonia.OpenGL.OpenGlException)
        {
            System.Diagnostics.Trace.TraceWarning("Preview GPU feature unavailable: {0}", error.Message);
        }
    }

    internal void RequestApplicationExit()
    {
        IsApplicationExitRequested = true;
        Close();
    }

    internal ICommand GetCommand(WorkbenchCommand command) => ViewModel.GetCommand(command);
    internal Task OpenMediaAsync(string path, bool updateProject) => Session.OpenMediaAsync(path, updateProject);

    internal async Task<bool> CloseProjectFromMcpAsync(int unsavedChoice, CancellationToken cancellationToken)
    {
        if (closing || closeCompleted || disposeTask is not null)
        {
            return false;
        }
        closing = true;
        closeOperation = CompleteCloseAsync(unsavedChoice, cancellationToken);
        await closeOperation;
        return closeCompleted;
    }

    /// <inheritdoc />
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!closeCompleted && disposeTask?.IsCompletedSuccessfully != true)
        {
            e.Cancel = true;
            if (!closing)
            {
                closing = true;
                closeOperation = CompleteCloseAsync();
            }
        }
        base.OnClosing(e);
    }

    private async Task CompleteCloseAsync(int? unsavedChoice = null, CancellationToken cancellationToken = default)
    {
        try
        {
            if (effectLibraryCoordinator.Window is { } library)
            {
                library.Close();
                await library.CloseCompletion;
                if (library.IsVisible)
                {
                    closing = false;
                    IsApplicationExitRequested = false;
                    return;
                }
            }
            if (!await designer.CloseAsync() || !await Session.RequestCloseAsync(layouts.FlushAsync, unsavedChoice, cancellationToken))
            {
                closing = false;
                IsApplicationExitRequested = false;
                return;
            }
            await DisposeOnceAsync();
            closeCompleted = true;
            Close();
        }
        catch (Exception error)
        {
            closing = false;
            IsApplicationExitRequested = false;
            if (unsavedChoice is not null)
            {
                throw;
            }
            Session.ShowError(error);
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        if (closeOperation is { IsCompleted: false } pendingClose)
        {
            return new(DisposeAfterCloseAsync(pendingClose));
        }
        return DisposeOnceAsync();
    }

    private async Task DisposeAfterCloseAsync(Task pendingClose)
    {
        await pendingClose;
        await DisposeOnceAsync();
    }

    private ValueTask DisposeOnceAsync()
    {
        disposeTask ??= DisposeCoreAsync();
        return new(disposeTask);
    }

    private async Task DisposeCoreAsync()
    {
        Opened -= OnUpdateOwnerOpened;
        updates.ReleaseOwner(this);
        if (ownsUpdates)
        {
            updates.Dispose();
        }
        DisposeTaskCenter();
        ViewModel.Log.PropertyChanged -= OnLogChanged;
        workspaceHost.IsEnabled = false;
        clockTimer.Stop();
        effectLibraryCoordinator.EffectScriptErrorReported -= RevealEffectScriptError;
        Session.PrepareProjectReplacementAsync = null;
        await designer.DisposeAsync();
        effectLibraryCoordinator.Dispose();
        await effectLibraryCoordinator.TransferCompletion;
        await effectLibraryCoordinator.DisposalCompletion;
        await effectLibraryCoordinator.DeletionCompletion;
        settingsCoordinator.Dispose();
        await Task.WhenAll(settingsCoordinator.TransferCompletion, settingsCoordinator.DisposalCompletion);
        aboutWindow?.Close();
        try
        {
            try
            {
                if (!Session.IsClosing)
                {
                    await layouts.FlushAsync();
                }
            }
            finally
            {
                layouts.Dispose();
                await Session.DisposeAsync();
            }
        }
        finally
        {
            foreach (var panel in panels.Values.OfType<IWorkbenchPanelView>())
            {
                if (panel is IAsyncDisposable asynchronous)
                {
                    await asynchronous.DisposeAsync();
                }
                else
                {
                    panel.Dispose();
                }
            }
            ViewModel.PropertyChanged -= OnViewModelChanged;
            ViewModel.DraftErrorFocusRequested -= OnDraftErrorFocusRequested;
            ViewModel.PanelActivationRequested -= OnPanelActivationRequested;
            Session.PreferencesChanged -= OnPreferencesChanged;
            layouts.Changed -= OnLayoutChanged;
            layouts.Error -= OnLayoutError;
            layouts.FloatingWindowTitleChanged -= OnFloatingWindowTitleChanged;
            windowRegistry.FocusCommandContextChanged -= OnFocusCommandContextChanged;
            windowRegistry.Dispose();
        }
    }

    private void OnFocusCommandContextChanged(object? sender, EventArgs e) =>
        ((IAsyncRelayCommand)ViewModel.GetCommand(WorkbenchCommand.MERGE_SUBTITLE)).NotifyCanExecuteChanged();

    private void OnUpdateOwnerOpened(object? sender, EventArgs e) => updates.SetOwner(this, RegisterAuxiliaryWindow);

    private void RegisterAuxiliaryWindow(Window window)
    {
        windowRegistry.RegisterAuxiliary(window);
    }

    private void RegisterWorkspaceWindow(Window window)
    {
        WindowWorkbenchDialogService.AttachColorPicker(window, Session.ApplicationContext.ColorPalette, RegisterAuxiliaryWindow);
        windowRegistry.Register(window, () => window switch
        {
            WorkbenchFloatingHostWindow => $"{ViewModel.Title} — {floatingTitles.GetValueOrDefault(window, string.Empty)}",
            LayoutPresetManagerWindow => $"{Localization.Get("Layout.Manage")} — AegiNext",
            _ => $"{Localization.Get("Layout.SaveAs")} — AegiNext"
        }, role: window is WorkbenchFloatingHostWindow ? WorkbenchWindowRole.FLOATING : WorkbenchWindowRole.AUXILIARY);
        window.Closed += (_, _) => floatingTitles.Remove(window);
    }

    private Task OpenDesignerAsync(string? source = null, string? name = null)
    {
        return closing || disposeTask is not null || Session.IsProjectBusy
            ? Task.CompletedTask : designer.OpenAsync(this, source, name);
    }

    private async Task HandleHostCommandAsync(WorkbenchHostCommandEventArgs request)
    {
        if (request.Command is WorkbenchCommand.END_TEXT_INPUT or WorkbenchCommand.COPY_CLIPS or WorkbenchCommand.PASTE_CLIPS)
        {
            windowRegistry.TryExecuteFocusCommand(request.Command);
        }
        else if (request.Command == WorkbenchCommand.AUTO_TIMING)
        {
            if (layouts.IsVisible(WorkbenchPanelIds.SPEECH_ANALYSIS))
            {
                layouts.Activate(WorkbenchPanelIds.SPEECH_ANALYSIS);
            }
            else
            {
                layouts.Float(WorkbenchPanelIds.SPEECH_ANALYSIS, new Size(960, 540));
            }
        }
        else if (request.Command == WorkbenchCommand.OPEN_EFFECT_DESIGNER)
        {
            await OpenDesignerAsync();
        }
        else if (request.Command == WorkbenchCommand.OPEN_SETTINGS)
        {
            OpenSettings(request.SettingsPage);
        }
        else if (request.Command is WorkbenchCommand.OPEN_STYLE_LIBRARY or WorkbenchCommand.OPEN_EFFECT_SCRIPT_LIBRARY or
                 WorkbenchCommand.OPEN_VOICE_LIBRARY or WorkbenchCommand.OPEN_EXPORT_PRESET_LIBRARY or WorkbenchCommand.OPEN_EFFECT_LIBRARY_TRANSFER)
        {
            await OpenEffectLibraryAsync(request.Command switch
            {
                WorkbenchCommand.OPEN_STYLE_LIBRARY => EffectLibraryPage.STYLES,
                WorkbenchCommand.OPEN_EFFECT_SCRIPT_LIBRARY => EffectLibraryPage.EFFECTS,
                WorkbenchCommand.OPEN_VOICE_LIBRARY => EffectLibraryPage.VOICES,
                WorkbenchCommand.OPEN_EXPORT_PRESET_LIBRARY => EffectLibraryPage.EXPORT_PRESETS,
                _ => EffectLibraryPage.TRANSFER
            });
        }
        else if (request.Command == WorkbenchCommand.OPEN_ABOUT)
        {
            OpenAbout();
        }
        else if (request.Command == WorkbenchCommand.CHECK_UPDATES)
        {
            await updates.CheckManuallyAsync();
        }
        else if (request.Command is WorkbenchCommand.VIEW_VIDEO_INFO or WorkbenchCommand.OPEN_SUBTITLE_DETAILS)
        {
            if (request.Command == WorkbenchCommand.OPEN_SUBTITLE_DETAILS && !ViewModel.TryCommitDrafts())
            {
                return;
            }

            var panelId = request.Command == WorkbenchCommand.VIEW_VIDEO_INFO
                ? WorkbenchPanelIds.VIDEO_INFO : WorkbenchPanelIds.SUBTITLE_DETAILS;
            if (layouts.IsVisible(panelId))
            {
                layouts.Activate(panelId);
            }
            else
            {
                layouts.Float(panelId, panelId == WorkbenchPanelIds.VIDEO_INFO ? new Size(480, 720) : null);
            }
        }
        else if (request.Command == WorkbenchCommand.CLOSE_PROJECT)
        {
            Close();
        }
        else if (request.Command == WorkbenchCommand.EXIT)
        {
            RequestApplicationExit();
        }
        else if (request.Command == WorkbenchCommand.LAYOUT_SAVE)
        {
            if (layouts.Presets.Single(preset => preset.Id == layouts.CurrentPresetId).IsReadOnly)
            {
                await layouts.ShowSaveAsAsync();
            }
            else
            {
                await layouts.SaveAsync();
            }
        }
        else if (request.Command == WorkbenchCommand.LAYOUT_SAVE_AS)
        {
            await layouts.ShowSaveAsAsync();
        }
        else if (request.Command == WorkbenchCommand.LAYOUT_MANAGE)
        {
            await layouts.ShowManagerAsync();
        }
        else if (request.Command == WorkbenchCommand.LAYOUT_RESTORE_DEFAULT)
        {
            await layouts.RestoreDefaultAsync();
        }
        else
        {
            var id = request.Command switch
            {
                WorkbenchCommand.VIEW_PREVIEW => "preview", WorkbenchCommand.VIEW_TIMELINE => "timeline",
                WorkbenchCommand.VIEW_SUBTITLES => "subtitles", WorkbenchCommand.VIEW_STYLES => "styles",
                WorkbenchCommand.VIEW_ASSETS => WorkbenchPanelIds.ASSETS,
                WorkbenchCommand.VIEW_DRAWING_TOOLS => WorkbenchPanelIds.DRAWING_TOOLS,
                WorkbenchCommand.VIEW_MASKS => WorkbenchPanelIds.MASKS,
                WorkbenchCommand.VIEW_EFFECT_PRESETS => WorkbenchPanelIds.EFFECT_PRESETS,
                WorkbenchCommand.VIEW_EFFECTS => "effects", WorkbenchCommand.VIEW_EXPORT => "export",
                WorkbenchCommand.VIEW_LOG => WorkbenchPanelIds.LOG, _ => null
            };
            if (id is not null)
            {
                layouts.Activate(id);
            }
        }
    }

    private void OnLayoutChanged(object? sender, EventArgs e) => RefreshLayoutMenu();
    private void OnLogChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LogPanelViewModel.UnreadErrorCount))
        {
            RefreshLogIndicator();
        }
    }

    private void RefreshLogIndicator()
    {
        var count = ViewModel.Log.UnreadErrorCount;
        layouts.SetPanelUnreadCount(WorkbenchPanelIds.LOG, count);
        menuCatalog.UpdateUnreadLogErrors(count);
    }
    private void OnLayoutError(object? sender, EventArgs e)
    {
        if (layouts.LastError is { } error)
        {
            Session.ShowError(new InvalidOperationException(error));
        }
    }
    private void OnFloatingWindowTitleChanged(Window window, string title)
    {
        floatingTitles[window] = title;
        windowRegistry.RefreshTitles();
    }
    private void RefreshLayoutMenu()
    {
        var choices = layouts.Presets.Select(preset =>
        {
            if (!presetCommands.TryGetValue(preset.Id, out var command))
            {
                command = new AsyncRelayCommand(async () =>
                {
                    await Session.RunCommandAsync(() => layouts.ApplyPresetAsync(preset.Id));
                    RefreshLayoutMenu();
                }, () => !Session.IsProjectBusy && !Session.IsClosing);
                presetCommands.Add(preset.Id, command);
            }
            return new LayoutMenuChoice(preset.Id, WorkbenchLayoutController.GetPresetName(preset),
                preset.Id == layouts.CurrentPresetId, command);
        }).ToArray();
        menuCatalog.UpdateLayouts(choices, layouts.IsModified);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewModel.Title))
        {
            windowRegistry.RefreshTitles();
        }
        else if (e.PropertyName == nameof(ViewModel.Error))
        {
            settingsWindow?.ShowError(ViewModel.Error);
        }
        else if (e.PropertyName == nameof(ViewModel.IsBusy))
        {
            RefreshPanelAvailability();
            foreach (var command in presetCommands.Values.OfType<AsyncRelayCommand>())
            {
                command.NotifyCanExecuteChanged();
            }
        }
    }
    private void OnPanelActivationRequested(string panelId) => layouts.Activate(panelId);

    private void FocusContinuedSubtitleInput(Window sourceWindow, Guid subtitleId)
    {
        var subtitles = (SubtitlesPanelView)panels[WorkbenchPanelIds.SUBTITLES];
        windowRegistry.TransferKeyboardFocus(sourceWindow, () =>
        {
            layouts.Activate(WorkbenchPanelIds.SUBTITLES);
            UpdateLayout();
            if (TopLevel.GetTopLevel(subtitles) is not Window targetWindow)
            {
                return null;
            }

            if (ReferenceEquals(targetWindow, this) && !IsActive)
            {
                Activate();
            }

            return subtitles.FocusContentInput(subtitleId) ? targetWindow : null;
        });
    }

    private void OnDraftErrorFocusRequested(object? sender, EventArgs e)
    {
        var id = ViewModel.InvalidPanelId ?? "subtitles";
        if (panels.TryGetValue(id, out var panel) && panel is IWorkbenchPanelView input)
        {
            layouts.Activate(id);
            input.FocusInvalidField(ViewModel.InvalidFieldKey);
        }
    }
    private void RefreshPanelAvailability()
    {
        foreach (var pair in panels)
        {
            if (pair.Key != WorkbenchPanelIds.LOG)
            {
                pair.Value.SetCurrentValue(InputElement.IsEnabledProperty, !Session.IsClosing &&
                    !Session.ApplicationContext.Tasks.IsEditingRestricted(Session.TaskScope));
            }
        }
    }

    private void OnPreferencesChanged(object? sender, EventArgs e) => ApplyWindowPreferences();
    private void ApplyWindowPreferences()
    {
        windowRegistry.UpdatePreferences(Session.Preferences);
        ViewModel.Log.RefreshLanguage();
    }
}
