using AegiNext.Core.Presets;
using AegiNext.Desktop.Settings.Koumori;
using AegiNext.Application.Presets;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings.Projects;
using AegiNext.Desktop.Settings.Preview;
using AegiNext.Desktop.Settings.Tasks;
using AegiNext.Desktop.Settings.AudioAnalysis;
using AegiNext.Desktop.Settings.TimingPostProcessor;
using AegiNext.Desktop.Settings.Updates;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;

namespace AegiNext.Desktop.Settings;

/// <summary>Set the host, which only combines pages, presents themes, and forwards semantic requests.</summary>
public sealed partial class SettingsWindow : Window
{
    private bool allowClose;
    private bool preparingClose;
    private readonly HashSet<CancellationTokenSource> operationErrorPresentations = [];
    internal Task CloseCompletion { get; private set; } = Task.CompletedTask;
    internal Action<Window>? RegisterOperationDialog { get; set; }
    /// <summary>Used by the XAML loader to configure default settings for the host.</summary>
    public SettingsWindow() : this(new WorkbenchPreferences())
    {
    }

    /// <summary>Create a settings window for using explicit preference snapshots.</summary>
    public SettingsWindow(WorkbenchPreferences preferences) : this(new SettingsWindowViewModel(preferences), preferences)
    {
    }

    /// <summary>The model is set by the compose root. The window does not read global preferences.</summary>
    public SettingsWindow(SettingsWindowViewModel viewModel, WorkbenchPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ViewModel = viewModel;
        DataContext = viewModel;
        AvaloniaXamlLoader.Load(this);
        TitleBar = this.FindControl<WindowTitleBar>("SettingsTitleBar")!;
        viewModel.Mcp.WriteClipboardAsync = async text =>
        {
            var clipboard = Clipboard ?? throw new InvalidOperationException("Clipboard is unavailable.");
            await clipboard.SetTextAsync(text);
        };
        viewModel.Appearance.Changed += OnAppearanceChanged;
        viewModel.LightColors.ConfirmResetAsync = ConfirmResetColorsAsync;
        viewModel.DarkColors.ConfirmResetAsync = ConfirmResetColorsAsync;
        viewModel.LightColors.Changed += OnColorsChanged;
        viewModel.DarkColors.Changed += OnColorsChanged;
        ActualThemeVariantChanged += OnActualThemeChanged;
        viewModel.Shortcuts.Changed += OnShortcutsChanged;
        viewModel.Media.DecodeModeChanged += OnPreviewDecodeModeChanged;
        viewModel.Projects.Changed += OnProjectsChanged;
        viewModel.Preview.Changed += OnPreviewChanged;
        viewModel.Tasks.Changed += OnTasksChanged;
        viewModel.Updates.Changed += OnUpdatesChanged;
        viewModel.AudioAnalysis.Changed += OnAudioAnalysisChanged;
        viewModel.Koumori.Changed += OnKoumoriChanged;
        viewModel.AudioAnalysis.RebuildRequested += OnAudioAnalysisRebuildRequested;
        viewModel.TimingPostProcessor.Changed += OnTimingPreferencesChanged;
        viewModel.TimingPostProcessor.AssociateRequested += OnTimingAssociateRequested;
        viewModel.TimingPostProcessor.UnlinkRequested += OnTimingUnlinkRequested;
        Deactivated += OnDeactivated;
        Closed += OnClosed;
        Closing += OnClosing;
        Localization.LanguageChanged += OnLanguageChanged;
        UpdatePreferences(preferences);
    }

    public event EventHandler<SettingsAppearanceChangedEventArgs>? AppearanceChanged;
    public event EventHandler<SettingsColorsChangedEventArgs>? ColorsChanged;
    public event EventHandler<SettingsShortcutsChangedEventArgs>? ShortcutsChanged;
    public event EventHandler<SettingsPreviewDecodeModeChangedEventArgs>? PreviewDecodeModeChanged;
    public event EventHandler<ProjectPreferencesChangedEventArgs>? ProjectsChanged;
    public event EventHandler<PreviewSettingsChangedEventArgs>? PreviewChanged;
    public event EventHandler<TaskSettingsChangedEventArgs>? TasksChanged;
    public event EventHandler<UpdateSettingsChangedEventArgs>? UpdatesChanged;
    public event EventHandler<AudioAnalysisPreferencesChangedEventArgs>? AudioAnalysisChanged;
    public event EventHandler<KoumoriPreferencesChangedEventArgs>? KoumoriChanged;
    public event EventHandler<AudioAnalysisRebuildRequestedEventArgs>? AudioAnalysisRebuildRequested;
    public event EventHandler<TimingPostProcessorPreferencesChangedEventArgs>? TimingPreferencesChanged;
    public event EventHandler<TimingPostProcessorAssociationEventArgs>? TimingAssociateRequested;
    public event EventHandler<TimingPostProcessorAssociationEventArgs>? TimingUnlinkRequested;
    public SettingsWindowViewModel ViewModel { get; }
    public WindowTitleBar TitleBar { get; }
    public SettingsPage CurrentPage => ViewModel.CurrentPage;
    public bool IsShortcutCaptureActive => ViewModel.Shortcuts.IsCaptureActive;

    /// <summary>On the selection page, all drafts remain in the page model.</summary>
    public void SelectPage(SettingsPage page)
    {
        if (!Enum.IsDefined(page))
        {
            throw new ArgumentOutOfRangeException(nameof(page));
        }

        ViewModel.PageIndex = (int)page;
    }

    /// <summary>Update the already persisted appearance; use the shortcut key to edit the draft while keeping it independent.</summary>
    public void UpdatePreferences(WorkbenchPreferences value)
    {
        ArgumentNullException.ThrowIfNull(value);
        value.Validate();
        RequestedThemeVariant = value.Theme switch
        {
            WorkbenchTheme.LIGHT => ThemeVariant.Light,
            WorkbenchTheme.DARK => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
        ViewModel.Appearance.UpdatePreferences(value);
        ViewModel.EffectCanvas.UpdatePreferences(value.EffectCanvas);
        ViewModel.IsLightTheme = ActualThemeVariant == ThemeVariant.Light;
        ViewModel.LightColors.UpdatePreferences(value);
        ViewModel.DarkColors.UpdatePreferences(value);
        ViewModel.Media.UpdatePreferences(value);
        ViewModel.Projects.UpdatePreferences(value.Projects);
        ViewModel.Preview.UpdatePreferences(value);
        ViewModel.Tasks.UpdatePreferences(value);
        ViewModel.Updates.UpdatePreferences(value);
        ViewModel.AudioAnalysis.UpdatePreferences(value);
        ViewModel.Koumori.UpdatePreferences(value);
        ViewModel.TimingPostProcessor.UpdatePreferences(value);
        RefreshLanguage();
    }

    /// <summary>Immediately refresh the language settings for each page. Unconfirmed inputs will be retained.</summary>
    public void RefreshLanguage()
    {
        ViewModel.RefreshLanguage();
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        RefreshLanguage();
    }

    private void OnActualThemeChanged(object? sender, EventArgs e)
    {
        ViewModel.IsLightTheme = ActualThemeVariant == ThemeVariant.Light;
    }

    internal void CloseImmediately()
    {
        allowClose = true;
        Close();
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        foreach (var presentation in operationErrorPresentations.ToArray())
        {
            presentation.Cancel();
        }
        if (allowClose)
        {
            return;
        }
        if (preparingClose)
        {
            e.Cancel = true;
            return;
        }

        var preferencesCompletion = Task.WhenAll(ViewModel.Mcp.FlushPendingSettingsAsync(), ViewModel.SpeechAnalysis.CancelOperations());
        var prepareColorTags = ViewModel.ColorTags.SaveDraftAsync is not null;
        if (preferencesCompletion.IsCompleted && (!prepareColorTags || !ViewModel.ColorTags.IsDirty && ViewModel.NavigationCompletion.IsCompleted &&
            ViewModel.ColorTags.Completion.IsCompleted))
        {
            return;
        }

        e.Cancel = true;
        CloseCompletion = PrepareCloseAsync(e.CloseReason == WindowCloseReason.OwnerWindowClosing ? Owner as Window : null,
            preferencesCompletion, prepareColorTags);
    }

    private async Task PrepareCloseAsync(Window? closingOwner, Task preferencesCompletion, bool prepareColorTags)
    {
        preparingClose = true;
        try
        {
            await preferencesCompletion;
            if (prepareColorTags)
            {
                await ViewModel.NavigationCompletion;
                await ViewModel.ColorTags.Completion;
                if (!allowClose && !await ViewModel.ColorTags.PrepareToLeaveAsync())
                {
                    return;
                }
            }
            if (!allowClose)
            {
                allowClose = true;
                Close();
            }
            if (closingOwner is not null)
            {
                Dispatcher.UIThread.Post(closingOwner.Close);
            }
        }
        finally
        {
            preparingClose = false;
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        RegisterOperationDialog = null;
        ViewModel.Mcp.Dispose();
        ViewModel.UserData.Dispose();
        ViewModel.SpeechAnalysis.Dispose();
        Localization.LanguageChanged -= OnLanguageChanged;
        ViewModel.Appearance.Changed -= OnAppearanceChanged;
        ViewModel.LightColors.ConfirmResetAsync = null;
        ViewModel.DarkColors.ConfirmResetAsync = null;
        ViewModel.LightColors.Changed -= OnColorsChanged;
        ViewModel.DarkColors.Changed -= OnColorsChanged;
        ActualThemeVariantChanged -= OnActualThemeChanged;
        ViewModel.Shortcuts.Changed -= OnShortcutsChanged;
        ViewModel.Media.DecodeModeChanged -= OnPreviewDecodeModeChanged;
        ViewModel.Projects.Changed -= OnProjectsChanged;
        ViewModel.Preview.Changed -= OnPreviewChanged;
        ViewModel.Tasks.Changed -= OnTasksChanged;
        ViewModel.Updates.Changed -= OnUpdatesChanged;
        ViewModel.AudioAnalysis.Changed -= OnAudioAnalysisChanged;
        ViewModel.Koumori.Changed -= OnKoumoriChanged;
        ViewModel.AudioAnalysis.RebuildRequested -= OnAudioAnalysisRebuildRequested;
        ViewModel.TimingPostProcessor.Changed -= OnTimingPreferencesChanged;
        ViewModel.TimingPostProcessor.AssociateRequested -= OnTimingAssociateRequested;
        ViewModel.TimingPostProcessor.UnlinkRequested -= OnTimingUnlinkRequested;
        Deactivated -= OnDeactivated;
        Closed -= OnClosed;
        Closing -= OnClosing;
        ViewModel.Shortcuts.CancelCapture();
        ViewModel.ColorTags.Dispose();
    }

    private void OnAppearanceChanged(object? sender, SettingsAppearanceChangedEventArgs e)
    {
        AppearanceChanged?.Invoke(this, e);
    }

    private void OnColorsChanged(object? sender, SettingsColorsChangedEventArgs e)
    {
        ColorsChanged?.Invoke(this, e);
    }

    private void OnShortcutsChanged(object? sender, SettingsShortcutsChangedEventArgs e)
    {
        ShortcutsChanged?.Invoke(this, e);
    }

    private void OnPreviewDecodeModeChanged(object? sender, SettingsPreviewDecodeModeChangedEventArgs e)
    {
        PreviewDecodeModeChanged?.Invoke(this, e);
    }

    private void OnProjectsChanged(object? sender, ProjectPreferencesChangedEventArgs e)
    {
        ProjectsChanged?.Invoke(this, e);
    }

    private void OnPreviewChanged(object? sender, PreviewSettingsChangedEventArgs e)
    {
        PreviewChanged?.Invoke(this, e);
    }

    private void OnTasksChanged(object? sender, TaskSettingsChangedEventArgs e)
    {
        TasksChanged?.Invoke(this, e);
    }

    private void OnUpdatesChanged(object? sender, UpdateSettingsChangedEventArgs e)
    {
        UpdatesChanged?.Invoke(this, e);
    }

    private void OnKoumoriChanged(object? sender, KoumoriPreferencesChangedEventArgs e)
    {
        KoumoriChanged?.Invoke(this, e);
    }

    private void OnAudioAnalysisChanged(object? sender, AudioAnalysisPreferencesChangedEventArgs e)
    {
        AudioAnalysisChanged?.Invoke(this, e);
    }

    private void OnAudioAnalysisRebuildRequested(object? sender, AudioAnalysisRebuildRequestedEventArgs e)
    {
        AudioAnalysisRebuildRequested?.Invoke(this, e);
    }

    private void OnTimingPreferencesChanged(object? sender, TimingPostProcessorPreferencesChangedEventArgs e)
    {
        TimingPreferencesChanged?.Invoke(this, e);
    }

    private void OnTimingAssociateRequested(object? sender, TimingPostProcessorAssociationEventArgs e)
    {
        TimingAssociateRequested?.Invoke(this, e);
    }

    private void OnTimingUnlinkRequested(object? sender, TimingPostProcessorAssociationEventArgs e)
    {
        TimingUnlinkRequested?.Invoke(this, e);
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        ViewModel.Shortcuts.CancelCapture();
    }

    /// <summary>The shortcut keys have been persisted.</summary>
    public void UpdateShortcuts(IEnumerable<ShortcutBinding> bindings)
    {
        ViewModel.Shortcuts.UpdateBindings(bindings);
    }

    /// <summary>Synchronization with post-processing allows for the association of previously saved styles.</summary>
    public void UpdateStyles(IEnumerable<SubtitleStylePreset> presets)
    {
        ViewModel.TimingPostProcessor.UpdateStyles(presets);
    }

    /// <summary>Display errors related to session storage or project processes.</summary>
    public void ShowError(string? message)
    {
        ViewModel.ShowError(message);
    }

    private async Task<bool> ConfirmResetColorsAsync(bool isLight)
    {
        var result = await ShowMessageBox.Common(new()
        {
            Owner = this,
            RegisterWindow = RegisterOperationDialog,
            TitleProvider = () => Localization.Get("Settings.ResetColors"),
            MessageProvider = () => Localization.Format("Settings.ResetColorsPrompt",
                Localization.Get(isLight ? "Settings.Light" : "Settings.Dark")),
            OkButtonTextProvider = () => Localization.Get("Settings.Reset"),
            IconKind = MessageBoxIcon.WARN,
            ShowCancel = true,
            DefaultAction = MessageBoxAction.CANCEL
        });
        return result.IsConfirmed && IsVisible;
    }

    internal async Task ShowOperationErrorAsync(string message, CancellationToken cancellationToken = default)
    {
        if (!IsVisible || cancellationToken.IsCancellationRequested)
        {
            return;
        }
        using var presentation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        operationErrorPresentations.Add(presentation);
        try
        {
            await ShowMessageBox.Common(new()
            {
                Owner = this,
                TitleProvider = () => Title ?? string.Empty,
                Detail = message,
                IconKind = MessageBoxIcon.ERROR,
                RegisterWindow = RegisterOperationDialog,
                CancellationToken = presentation.Token
            });
        }
        catch (OperationCanceledException) when (presentation.IsCancellationRequested)
        {
        }
        finally
        {
            operationErrorPresentations.Remove(presentation);
        }
    }
}
