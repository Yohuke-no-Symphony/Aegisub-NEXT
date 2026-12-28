using AegiNext.Application.Presets;
using AegiNext.Core.Presets;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.EffectLibrary.Effects;
using AegiNext.Desktop.EffectLibrary.Styles;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Workspace;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;

namespace AegiNext.Desktop.EffectLibrary;

/// <summary>A non-modal window for editing and sharing personal materials.</summary>
public sealed partial class EffectLibraryWindow : Window
{
    private bool allowClose;
    private bool preparingClose;
    private Window? pendingClosingOwner;
    private readonly EffectScriptLibraryView effectsView;
    internal Task CloseCompletion { get; private set; } = Task.CompletedTask;
    internal Task DisposalCompletion { get; private set; } = Task.CompletedTask;

    /// <summary>Used to construct the effect library window for XAML.</summary>
    public EffectLibraryWindow() : this(new WorkbenchPreferences())
    {
    }

    /// <summary>Use explicit preferences to create effect libraries.</summary>
    public EffectLibraryWindow(WorkbenchPreferences preferences) : this(new EffectLibraryWindowViewModel(preferences), preferences)
    {
    }

    /// <summary>The page composition model is injected by the host.</summary>
    public EffectLibraryWindow(EffectLibraryWindowViewModel viewModel, WorkbenchPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ViewModel = viewModel;
        DataContext = viewModel;
        AvaloniaXamlLoader.Load(this);
        TitleBar = this.FindControl<WindowTitleBar>("EffectLibraryTitleBar")!;
        effectsView = this.FindControl<EffectScriptLibraryView>("EffectsView")!;
        viewModel.Styles.UpsertRequested += OnUpsertStyleRequested;
        viewModel.Styles.DeleteRequested += OnDeleteStyleRequested;
        viewModel.Styles.ApplyRequested += OnApplyStyleRequested;
        viewModel.Styles.CaptureRequested += OnCaptureStyleRequested;
        viewModel.Styles.ImportRequested += OnImportStylesRequested;
        viewModel.Styles.ExportRequested += OnExportStylesRequested;
        viewModel.Effects.SaveRequested += OnUpsertEffectRequested;
        viewModel.Effects.DeleteRequested += OnDeleteEffectRequested;
        viewModel.Effects.ImportRequested += OnImportEffectRequested;
        viewModel.Effects.ExportRequested += OnExportEffectRequested;
        viewModel.Effects.ValidationFailed += OnEffectValidationFailed;
        Closed += OnClosed;
        Closing += OnClosing;
        Localization.LanguageChanged += OnLanguageChanged;
        UpdatePreferences(preferences);
    }

    internal void ConfigureDesigner(DesktopApplicationContext context, WorkbenchSession? session)
    {
        effectsView.ConfigureDesigner(context, session);
        AddHandler(KeyDownEvent, OnSaveScriptKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnSaveScriptKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Handled || CurrentPage != EffectLibraryPage.EFFECTS || args.Key != Key.S ||
            args.KeyModifiers != (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control))
        {
            return;
        }
        args.Handled = true;
        var effects = ViewModel.Effects;
        effects.FinishVisualInput?.Invoke();
        if (effects.SaveCommand.CanExecute(null))
        {
            effects.SaveCommand.Execute(null);
        }
    }

    public event EventHandler<LibraryStyleEventArgs>? UpsertStyleRequested;
    public event EventHandler<LibraryStyleDeleteEventArgs>? DeleteStyleRequested;
    public event EventHandler<LibraryStyleEventArgs>? CaptureStyleRequested;
    public event EventHandler<LibraryStyleEventArgs>? ApplyStyleRequested;
    public event EventHandler? ImportStylesRequested;
    public event EventHandler? ExportStylesRequested;
    public event EventHandler<LibraryEffectEventArgs>? UpsertEffectRequested;
    public event EventHandler<LibraryEffectDeleteEventArgs>? DeleteEffectRequested;
    public event EventHandler? ImportEffectRequested;
    public event EventHandler? ExportEffectRequested;
    public event EventHandler<EffectScriptValidationFailedEventArgs>? EffectValidationFailed;
    public EffectLibraryWindowViewModel ViewModel { get; }
    public WindowTitleBar TitleBar { get; }
    public EffectLibraryPage CurrentPage => ViewModel.CurrentPage;

    /// <summary>After processing the unsaved draft, select the specified page.</summary>
    public void SelectPage(EffectLibraryPage page)
    {
        if (!Enum.IsDefined(page))
        {
            throw new ArgumentOutOfRangeException(nameof(page));
        }

        ViewModel.PageIndex = (int)page;
    }

    /// <summary>Refresh the page language, and keep the draft for editing.</summary>
    public void RefreshLanguage()
    {
        ViewModel.RefreshLanguage();
        this.FindControl<TitleBarNavigation>("Navigation")!.RefreshLabels();
        LayoutHelper.InvalidateSelfAndChildrenMeasure(TitleBar);
    }

    private void SaveStyle(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        this.FindControl<StyleLibraryView>("StylesView")!.SaveStyle();
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        RefreshLanguage();
    }

    internal void CloseImmediately()
    {
        allowClose = true;
        DisposalCompletion = effectsView.DisposePreviewAsync();
        Close();
    }

    /// <summary>Present the current topic, keeping the draft of the materials.</summary>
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
        RefreshLanguage();
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (allowClose)
        {
            return;
        }
        if (ViewModel.Styles.SaveDraftAsync is null && ViewModel.Effects.SaveDraftAsync is null && ViewModel.ExportPresets.SaveDraftAsync is null)
        {
            DisposalCompletion = effectsView.DisposePreviewAsync();
            return;
        }
        e.Cancel = true;
        if (e.CloseReason == WindowCloseReason.OwnerWindowClosing)
        {
            pendingClosingOwner = Owner as Window;
        }
        if (!preparingClose)
        {
            CloseCompletion = PrepareCloseAsync();
        }
    }

    private async Task PrepareCloseAsync()
    {
        preparingClose = true;
        try
        {
            await ViewModel.NavigationCompletion;
            await ViewModel.Styles.SelectionCompletion;
            await ViewModel.Effects.SelectionCompletion;
            await ViewModel.ExportPresets.SelectionCompletion;
            await ViewModel.Voices.SelectionCompletion;
            if (allowClose || await ViewModel.Styles.PrepareToLeaveAsync() && await ViewModel.Effects.PrepareToLeaveAsync()
                && await ViewModel.ExportPresets.PrepareToLeaveAsync() && await ViewModel.Voices.PrepareToLeaveAsync())
            {
                DisposalCompletion = effectsView.DisposePreviewAsync();
                await DisposalCompletion;
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    allowClose = true;
                    Close();
                });
                if (pendingClosingOwner is { } closingOwner)
                {
                    Dispatcher.UIThread.Post(closingOwner.Close);
                }
            }
        }
        finally
        {
            pendingClosingOwner = null;
            preparingClose = false;
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        DisposalCompletion = effectsView.DisposePreviewAsync();
        this.FindControl<Styles.StyleLibraryView>("StylesView")!.Dispose();
        Localization.LanguageChanged -= OnLanguageChanged;
        ViewModel.Styles.UpsertRequested -= OnUpsertStyleRequested;
        ViewModel.Styles.DeleteRequested -= OnDeleteStyleRequested;
        ViewModel.Styles.ApplyRequested -= OnApplyStyleRequested;
        ViewModel.Styles.CaptureRequested -= OnCaptureStyleRequested;
        ViewModel.Styles.ImportRequested -= OnImportStylesRequested;
        ViewModel.Styles.ExportRequested -= OnExportStylesRequested;
        ViewModel.Effects.SaveRequested -= OnUpsertEffectRequested;
        ViewModel.Effects.DeleteRequested -= OnDeleteEffectRequested;
        ViewModel.Effects.ImportRequested -= OnImportEffectRequested;
        ViewModel.Effects.ExportRequested -= OnExportEffectRequested;
        ViewModel.Effects.ValidationFailed -= OnEffectValidationFailed;
        Closed -= OnClosed;
        Closing -= OnClosing;
    }

    private void OnUpsertStyleRequested(object? sender, LibraryStyleEventArgs e)
    {
        UpsertStyleRequested?.Invoke(this, e);
    }

    private void OnDeleteStyleRequested(object? sender, LibraryStyleDeleteEventArgs e)
    {
        DeleteStyleRequested?.Invoke(this, e);
    }

    private void OnApplyStyleRequested(object? sender, LibraryStyleEventArgs e)
    {
        ApplyStyleRequested?.Invoke(this, e);
    }

    private void OnCaptureStyleRequested(object? sender, LibraryStyleEventArgs e)
    {
        CaptureStyleRequested?.Invoke(this, e);
    }

    private void OnImportStylesRequested(object? sender, EventArgs e)
    {
        ImportStylesRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnExportStylesRequested(object? sender, EventArgs e)
    {
        ExportStylesRequested?.Invoke(this, e);
    }

    private void OnUpsertEffectRequested(object? sender, LibraryEffectEventArgs e)
    {
        UpsertEffectRequested?.Invoke(this, e);
    }

    private void OnDeleteEffectRequested(object? sender, LibraryEffectDeleteEventArgs e)
    {
        DeleteEffectRequested?.Invoke(this, e);
    }

    private void OnImportEffectRequested(object? sender, EventArgs e)
    {
        ImportEffectRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnExportEffectRequested(object? sender, EventArgs e)
    {
        ExportEffectRequested?.Invoke(this, e);
    }

    private void OnEffectValidationFailed(object? sender, EffectScriptValidationFailedEventArgs e)
    {
        EffectValidationFailed?.Invoke(this, e);
    }

    /// <summary>The status of the host on the synchronization effect library page.</summary>
    public void UpdateStyles(IEnumerable<SubtitleStylePreset> presets, Guid? selectedId = null)
    {
        ViewModel.Styles.UpdateStyles(presets, selectedId);
    }

    /// <summary>The status of the host on the synchronization effect library page.</summary>
    public void UpdateEffects(IEnumerable<EffectScriptPreset> presets, Guid? selectedId = null)
    {
        ViewModel.Effects.UpdateEffects(presets, selectedId);
    }

    /// <summary>The status of the host on the synchronization effect library page.</summary>
    public void SetEffectOperationBusy(bool busy)
    {
        ViewModel.Effects.IsBusy = busy;
    }

    /// <summary>The status of the host on the synchronization effect library page.</summary>
    public void SetSubtitlePositionMeasurement(Func<SubtitleStylePreset, SubtitlePositionMeasurement> measure)
    {
        ViewModel.Styles.SetPositionMeasurement(measure);
    }

    /// <summary>The status of the host on the synchronization effect library page.</summary>
    public void SetStyleOperationBusy(bool busy)
    {
        ViewModel.Styles.IsBusy = busy;
    }

    /// <summary>The status of the host on the synchronization effect library page.</summary>
    public void UpdateSelectionAvailability(bool available)
    {
        ViewModel.Styles.HasSelectedSubtitle = available;
    }

}
