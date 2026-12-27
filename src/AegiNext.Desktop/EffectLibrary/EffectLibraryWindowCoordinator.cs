using System.Collections.Immutable;
using System.ComponentModel;
using AegiNext.Core.Presets;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.EffectLibrary.Effects;
using AegiNext.Desktop.EffectLibrary.Transfer;
using AegiNext.Desktop.EffectLibrary.Voices;
using AegiNext.Desktop.EffectLibrary.ExportPresets;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Windowing;
using AegiNext.Desktop.Workspace;
using AegiNext.Desktop.Workspace.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;

namespace AegiNext.Desktop.EffectLibrary;

internal sealed class EffectLibraryWindowCoordinator(DesktopApplicationContext applicationContext,
    Func<Window, IWorkbenchDialogService>? createDialogs = null) : IDisposable
{
    private WorkbenchSession? session;
    private IWorkbenchDialogService? dialogs;
    private bool disposed;
    private IWindowChrome? chrome;
    private CancellationTokenSource? windowLifetime;
    private bool deletionActive;
    private EffectLibraryTransferCoordinator? transfer;
    private VoiceLibraryController? voiceLibrary;
    private LibraryExportPresetCoordinator? exportPresets;
    private Task closedExportCompletion = Task.CompletedTask;
    internal Task ExportCompletion => Task.WhenAll(closedExportCompletion, exportPresets?.Completion ?? Task.CompletedTask);
    private Task closedTransferCompletion = Task.CompletedTask;
    private Task closedDisposalCompletion = Task.CompletedTask;
    private Task closedVoiceLibraryCompletion = Task.CompletedTask;
    internal Task TransferCompletion => Task.WhenAll(closedTransferCompletion, transfer?.Completion ?? Task.CompletedTask);
    internal Task DisposalCompletion => Task.WhenAll(closedDisposalCompletion, closedVoiceLibraryCompletion, ExportCompletion,
        Window?.DisposalCompletion ?? Task.CompletedTask);
    internal Task DeletionCompletion { get; private set; } = Task.CompletedTask;
    internal event Action<WorkbenchLogEntry>? EffectScriptErrorReported;
    internal Func<string, string, Task>? CopyToDesignerAsync { get; init; }
    internal EffectLibraryWindow? Window { get; private set; }

    internal async Task OpenAsync(Window owner, WorkbenchSession? session = null, EffectLibraryPage? page = null,
        Action<Window>? registerWindow = null, Action<Window>? registerAuxiliaryWindow = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(owner);
        if (Window is { CloseCompletion.IsCompleted: false } closingWindow)
        {
            await closingWindow.CloseCompletion;
            ObjectDisposedException.ThrowIf(disposed, this);
        }
        if (Window is { } existing)
        {
            if (page is { } requested)
            {
                existing.SelectPage(requested);
            }
            existing.Activate();
            return;
        }
        var window = new EffectLibraryWindow(applicationContext.Preferences);
        WindowWorkbenchDialogService.AttachColorPicker(window, applicationContext.ColorPalette, registerAuxiliaryWindow);
        Window = window;
        this.session = session;
        dialogs = createDialogs?.Invoke(window) ?? new WindowWorkbenchDialogService(window, registerWindow: registerAuxiliaryWindow);
        windowLifetime = new();
        try
        {
            window.ViewModel.Styles.SetFonts(applicationContext.Fonts);
            window.ViewModel.Effects.PreviewFonts = applicationContext.Fonts.Catalog;
            window.ViewModel.Effects.UpdatePreviewStyles(applicationContext.StyleLibrary.Snapshot.Presets);
            window.ViewModel.Styles.SetPositionMeasurement((preset, text) => session is null
                ? MeasureDefaultPosition(preset, text) : session.MeasureStylePosition(preset, text));
            transfer = new(applicationContext, window.ViewModel.Transfer, dialogs, PrepareImportAsync);
            exportPresets = new(applicationContext, window, dialogs, session);
            voiceLibrary = new(window, applicationContext, dialogs, session, registerAuxiliaryWindow,
                (roleId, sampleHash, modelId) => transfer!.ExportDialogAsync(window.ViewModel.Voices.ShowError,
                    roleId, sampleHash, modelId));
            Subscribe(window);
            window.ViewModel.SetLoadError(applicationContext.EffectLibraryLoadError?.Message);
            window.UpdateStyles(applicationContext.StyleLibrary.Snapshot.Presets);
            window.UpdateEffects(applicationContext.EffectScriptLibrary.Snapshot.Presets);
            RefreshAvailability();
            if (page is { } selected)
            {
                window.SelectPage(selected);
            }
            if (registerWindow is null)
            {
                chrome = WindowChrome.Attach(window, window.TitleBar);
            }
            else
            {
                registerWindow(window);
            }
            window.Show(owner);
            _ = LoadPreviewFontsAsync(window);
        }
        catch
        {
            CancelWindowOperations();
            DisposeTransfer();
            DisposeEditors();
            Unsubscribe(window);
            Window = null;
            this.session = null;
            dialogs = null;
            window.CloseImmediately();
            closedDisposalCompletion = Task.WhenAll(closedDisposalCompletion, window.DisposalCompletion, window.ViewModel.OrderCompletion);
            chrome?.Dispose();
            chrome = null;
            throw;
        }
    }

    internal void Close() => Window?.Close();

    /// <summary>Ends the lifecycle of the window and its associated background operations.</summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        CancelWindowOperations();
        DisposeTransfer();
        DisposeEditors();
        Window?.CloseImmediately();
        EffectScriptErrorReported = null;
    }

    private void Subscribe(EffectLibraryWindow window)
    {
        window.ViewModel.PropertyChanged += OnPageChanged;
        window.ViewModel.GetRevision = () => applicationContext.EffectLibrary.Snapshot.Revision;
        window.ViewModel.SaveOrderAsync = (order, ids) => RunAsync(() =>
            applicationContext.RunBackgroundEffectLibraryOperationAsync(() =>
                applicationContext.EffectLibrary.ReorderAsync(order.Revision, order.Kind, ids)));
        var token = windowLifetime!.Token;
        window.ViewModel.Styles.PromptNameAsync = (suggestion, validate) => dialogs!.PromptLibraryNameAsync(
            "Settings.NewStyle", "Settings.Name", suggestion, validate, token);
        if (CopyToDesignerAsync is { } copy)
        {
            window.ViewModel.Effects.CopyToDesignerAsync = (source, name) => RunAsync(() => copy(source, name), true);
        }
        window.ViewModel.Effects.PromptNameAsync = (suggestion, validate) => dialogs!.PromptLibraryNameAsync(
            "Settings.NewEffect", "Settings.Name", suggestion, validate, token);
        window.ViewModel.Styles.SaveDraftAsync = preset => RunAsync(async () =>
        {
            await SaveStylePresetAsync(preset);
            if (!disposed && ReferenceEquals(Window, window))
            {
                window.ViewModel.Styles.SearchText = string.Empty;
                window.UpdateStyles(applicationContext.StyleLibrary.Snapshot.Presets, preset.Id);
            }
        });
        window.ViewModel.Effects.SaveDraftAsync = preset => RunAsync(async () =>
        {
            await applicationContext.RunEffectOperationAsync(() => applicationContext.EffectScriptLibrary.UpsertAsync(preset), reportError: false);
            if (!disposed && ReferenceEquals(Window, window))
            {
                window.ViewModel.Effects.SearchText = string.Empty;
                window.UpdateEffects(applicationContext.EffectScriptLibrary.Snapshot.Presets, preset.Id);
            }
        }, true);
        window.ViewModel.Styles.ConfirmLeaveAsync = () => dialogs!.ConfirmPresetChangesAsync(false);
        window.ViewModel.Effects.ConfirmLeaveAsync = () => dialogs!.ConfirmPresetChangesAsync(true);
        applicationContext.PreferencesChanged += OnPreferencesChanged;
        applicationContext.StylesChanged += OnStylesChanged;
        applicationContext.EffectsChanged += OnEffectsChanged;
        applicationContext.BusyChanged += OnBusyChanged;
        applicationContext.EffectLibraryLoadErrorChanged += OnLoadErrorChanged;
        applicationContext.LibraryOperationFailed += OnLibraryOperationFailed;
        applicationContext.Fonts.Changed += OnFontsChanged;
        window.UpsertStyleRequested += OnUpsertStyleRequested;
        window.DeleteStyleRequested += OnDeleteStyleRequested;
        window.CaptureStyleRequested += OnCaptureStyleRequested;
        window.ApplyStyleRequested += OnApplyStyleRequested;
        window.ImportStylesRequested += OnImportRequested;
        window.ImportEffectRequested += OnImportRequested;
        window.ViewModel.ExportPresets.ImportRequested += OnImportRequested;
        window.ViewModel.ExportPresets.OpenExportRequested += OnExportRequested;
        window.ExportStylesRequested += OnExportRequested;
        window.ExportEffectRequested += OnExportRequested;
        window.EffectValidationFailed += OnEffectValidationFailed;
        window.UpsertEffectRequested += OnUpsertEffectRequested;
        window.DeleteEffectRequested += OnDeleteEffectRequested;
        window.Closed += OnWindowClosed;
        if (session is { } active)
        {
            active.SelectionChanged += OnBusyChanged;
            active.Styles.BusyChanged += OnBusyChanged;
            active.StyleLibraryChanged += OnBusyChanged;
            active.EffectLibraryChanged += OnBusyChanged;
            active.ViewModel.PropertyChanged += OnSessionStateChanged;
        }
    }

    private void Unsubscribe(EffectLibraryWindow window)
    {
        window.ViewModel.PropertyChanged -= OnPageChanged;
        window.ViewModel.GetRevision = null;
        window.ViewModel.SaveOrderAsync = null;
        window.ViewModel.Styles.PromptNameAsync = null;
        window.ViewModel.Effects.CopyToDesignerAsync = null;
        window.ViewModel.Effects.PromptNameAsync = null;
        window.ViewModel.Styles.SaveDraftAsync = null;
        window.ViewModel.Effects.SaveDraftAsync = null;
        window.ViewModel.Styles.ConfirmLeaveAsync = null;
        window.ViewModel.Effects.ConfirmLeaveAsync = null;
        applicationContext.PreferencesChanged -= OnPreferencesChanged;
        applicationContext.StylesChanged -= OnStylesChanged;
        applicationContext.EffectsChanged -= OnEffectsChanged;
        applicationContext.BusyChanged -= OnBusyChanged;
        applicationContext.EffectLibraryLoadErrorChanged -= OnLoadErrorChanged;
        applicationContext.LibraryOperationFailed -= OnLibraryOperationFailed;
        applicationContext.Fonts.Changed -= OnFontsChanged;
        window.UpsertStyleRequested -= OnUpsertStyleRequested;
        window.DeleteStyleRequested -= OnDeleteStyleRequested;
        window.CaptureStyleRequested -= OnCaptureStyleRequested;
        window.ApplyStyleRequested -= OnApplyStyleRequested;
        window.ImportStylesRequested -= OnImportRequested;
        window.ImportEffectRequested -= OnImportRequested;
        window.ViewModel.ExportPresets.ImportRequested -= OnImportRequested;
        window.ViewModel.ExportPresets.OpenExportRequested -= OnExportRequested;
        window.ExportStylesRequested -= OnExportRequested;
        window.ExportEffectRequested -= OnExportRequested;
        window.EffectValidationFailed -= OnEffectValidationFailed;
        window.UpsertEffectRequested -= OnUpsertEffectRequested;
        window.DeleteEffectRequested -= OnDeleteEffectRequested;
        window.Closed -= OnWindowClosed;
        if (session is { } active)
        {
            active.SelectionChanged -= OnBusyChanged;
            active.Styles.BusyChanged -= OnBusyChanged;
            active.StyleLibraryChanged -= OnBusyChanged;
            active.EffectLibraryChanged -= OnBusyChanged;
            active.ViewModel.PropertyChanged -= OnSessionStateChanged;
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (sender is EffectLibraryWindow window && ReferenceEquals(Window, window))
        {
            CancelWindowOperations();
            DisposeTransfer();
            DisposeEditors();
            closedDisposalCompletion = Task.WhenAll(closedDisposalCompletion, window.DisposalCompletion, window.ViewModel.OrderCompletion);
            Unsubscribe(window);
            chrome?.Dispose();
            chrome = null;
            Window = null;
            session = null;
            dialogs = null;
        }
    }

    private void CancelWindowOperations()
    {
        windowLifetime?.Cancel();
        windowLifetime?.Dispose();
        windowLifetime = null;
        deletionActive = false;
    }

    private void DisposeTransfer()
    {
        if (transfer is { } current)
        {
            current.Dispose();
            closedTransferCompletion = Task.WhenAll(closedTransferCompletion, current.Completion);
            transfer = null;
        }
    }

    private void DisposeEditors()
    {
        if (exportPresets is { } presets)
        {
            presets.Dispose();
            closedExportCompletion = Task.WhenAll(closedExportCompletion, presets.Completion);
            exportPresets = null;
        }
        if (voiceLibrary is { } current)
        {
            current.Dispose();
            closedVoiceLibraryCompletion = Task.WhenAll(closedVoiceLibraryCompletion, current.Completion);
            voiceLibrary = null;
        }
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EffectLibraryWindowViewModel.IsVoicesVisible) &&
            Window?.ViewModel.IsVoicesVisible == false)
        {
            voiceLibrary?.StopAudition();
        }
    }

    private void OnPreferencesChanged(object? sender, EventArgs e) => Window?.UpdatePreferences(applicationContext.Preferences);
    private void OnStylesChanged(object? sender, EventArgs e)
    {
        Window?.UpdateStyles(applicationContext.StyleLibrary.Snapshot.Presets);
        Window?.ViewModel.Effects.UpdatePreviewStyles(applicationContext.StyleLibrary.Snapshot.Presets);
    }
    private void OnEffectsChanged(object? sender, EventArgs e)
    {
        Window?.UpdateEffects(applicationContext.EffectScriptLibrary.Snapshot.Presets);
    }
    private void OnBusyChanged(object? sender, EventArgs e) => RefreshAvailability();
    private void OnLoadErrorChanged(object? sender, EventArgs e) =>
        Window?.ViewModel.SetLoadError(applicationContext.EffectLibraryLoadError?.Message);

    private void OnLibraryOperationFailed(PersonalLibraryKind kind, Exception error)
    {
        if (kind is PersonalLibraryKind.STYLE or PersonalLibraryKind.EFFECT or PersonalLibraryKind.EFFECT_LIBRARY or PersonalLibraryKind.EXPORT)
        {
            Window?.ViewModel.SetBackgroundError(error.Message);
        }
    }

    private void OnSessionStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkbenchViewModel.IsBusy))
        {
            RefreshAvailability();
        }
    }
    private void RefreshAvailability()
    {
        var projectBusy = session is { } active && (active.IsProjectBusy || active.IsClosing);
        Window?.SetStyleOperationBusy(deletionActive || applicationContext.StylesBusy || projectBusy || session?.Styles.IsBusy == true);
        Window?.SetEffectOperationBusy(deletionActive || applicationContext.EffectsBusy || projectBusy || session?.EffectScripts.IsBusy == true);
        Window?.UpdateSelectionAvailability(session is { HasSelectedCue: true, IsProjectBusy: false, IsClosing: false });
        if (Window is { } window)
        {
            window.ViewModel.Transfer.ExternalBusy = deletionActive || applicationContext.StylesBusy || applicationContext.EffectsBusy || applicationContext.ExportPresetsBusy;
        }
    }

    private async Task<bool> PrepareImportAsync()
    {
        if (Window is not { } window || !await window.ViewModel.SelectPageAsync(EffectLibraryPage.TRANSFER))
        {
            return false;
        }
        await window.ViewModel.Styles.SelectionCompletion;
        await window.ViewModel.Effects.SelectionCompletion;
        await window.ViewModel.ExportPresets.SelectionCompletion;
        if (disposed || !ReferenceEquals(Window, window) || !await window.ViewModel.Styles.PrepareToLeaveAsync())
        {
            return false;
        }
        return !disposed && ReferenceEquals(Window, window) && await window.ViewModel.Effects.PrepareToLeaveAsync()
            && !disposed && ReferenceEquals(Window, window) && await window.ViewModel.ExportPresets.PrepareToLeaveAsync()
            && !disposed && ReferenceEquals(Window, window);
    }

    private void OnFontsChanged(object? sender, EventArgs e)
    {
        if (Window is { } window)
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(() => RefreshPreviewFonts(window));
                return;
            }
            RefreshPreviewFonts(window);
        }
    }

    private void RefreshPreviewFonts(EffectLibraryWindow target)
    {
        if (!disposed && ReferenceEquals(Window, target))
        {
            target.ViewModel.Effects.PreviewFonts = applicationContext.Fonts.Catalog;
        }
    }

    private async Task LoadPreviewFontsAsync(EffectLibraryWindow target)
    {
        try
        {
            await applicationContext.Fonts.EnsureLoadedAsync();
        }
        catch (Exception error)
        {
            if (!disposed && ReferenceEquals(Window, target))
            {
                target.ViewModel.Effects.SetPreviewError(error.Message);
            }
        }
    }

    private void OnImportRequested(object? sender, EventArgs e)
    {
        if (transfer is { } current)
        {
            _ = current.ImportAsync();
        }
    }

    private void OnExportRequested(object? sender, EventArgs e)
    {
        if (transfer is { } current && Window is { } target)
        {
            _ = current.ExportDialogAsync(target.ViewModel.RecordOperationError);
        }
    }

    private Task SaveStylePresetAsync(SubtitleStylePreset preset)
    {
        return applicationContext.RunStyleOperationAsync(() =>
        {
            var current = applicationContext.StyleLibrary.Snapshot.Presets.FirstOrDefault(value => value.Id == preset.Id);
            var updated = current is null ? preset : preset with { TimingPostProcessor = current.TimingPostProcessor };
            return applicationContext.StyleLibrary.UpsertAsync(updated);
        }, reportError: false);
    }

    private void OnUpsertStyleRequested(object? sender, LibraryStyleEventArgs e)
    {
        _ = RunAsync(() => SaveStylePresetAsync(e.Preset));
    }

    private void OnDeleteStyleRequested(object? sender, LibraryStyleDeleteEventArgs e)
    {
        RequestPresetDeletion(e.Ids, e.IsDraftOnly, e.DraftId, false);
    }

    private void RequestPresetDeletion(ImmutableArray<Guid> ids, bool isDraftOnly, Guid? draftId, bool effects)
    {
        if (disposed || deletionActive || Window is not { } target || dialogs is not { } service
            || windowLifetime is not { } cancellation || (effects ? applicationContext.EffectsBusy : applicationContext.StylesBusy))
        {
            return;
        }

        deletionActive = true;
        RefreshAvailability();
        var token = cancellation.Token;
        DeletionCompletion = RunAsync(async () =>
        {
            try
            {
                var names = isDraftOnly
                    ? ImmutableArray.Create(effects ? target.ViewModel.Effects.Name : target.ViewModel.Styles.Name)
                    : effects
                        ? ids.Select(id => applicationContext.EffectScriptLibrary.Snapshot.Presets.Single(preset => preset.Id == id).Name).ToImmutableArray()
                        : ids.Select(id => applicationContext.StyleLibrary.Snapshot.Presets.Single(preset => preset.Id == id).Name).ToImmutableArray();
                var accepted = await service.ConfirmPresetDeletionAsync(new(names, isDraftOnly), token).WaitAsync(token);
                token.ThrowIfCancellationRequested();
                if (!accepted || disposed || !ReferenceEquals(Window, target))
                {
                    return;
                }

                if (!isDraftOnly)
                {
                    if (effects)
                    {
                        await applicationContext.RunEffectOperationAsync(() => applicationContext.EffectScriptLibrary.RemoveAsync(ids, token), reportError: false);
                    }
                    else
                    {
                        await applicationContext.RunStyleOperationAsync(() => applicationContext.StyleLibrary.RemoveAsync(ids, token), reportError: false);
                    }
                }
                if (disposed || !ReferenceEquals(Window, target))
                {
                    return;
                }

                var currentDraftId = effects ? target.ViewModel.Effects.Draft?.Id : target.ViewModel.Styles.Draft?.Id;
                if (currentDraftId is { } current && (isDraftOnly ? current == draftId : ids.Contains(current)))
                {
                    if (effects)
                    {
                        target.ViewModel.Effects.DiscardDraft();
                    }
                    else
                    {
                        target.ViewModel.Styles.DiscardDraft();
                    }
                }
            }
            finally
            {
                if (ReferenceEquals(Window, target))
                {
                    deletionActive = false;
                    RefreshAvailability();
                }
            }
        }, effects);
    }

    private void OnCaptureStyleRequested(object? sender, LibraryStyleEventArgs e)
    {
        if (session is { } active && Window is { } target)
        {
            _ = RunAsync(async () =>
            {
                if (!await target.ViewModel.Styles.PrepareToLeaveAsync() || disposed || active.IsClosing ||
                    !ReferenceEquals(Window, target) || !ReferenceEquals(session, active) ||
                    target.ViewModel.Styles.SelectedStyle?.Id != e.Preset.Id || target.ViewModel.Styles.SelectedIds.Length != 1)
                {
                    return;
                }
                await active.Styles.QueueAsync(() => active.Styles.CaptureAsync(e.Preset.Id));
                if (!disposed && !active.IsClosing && ReferenceEquals(Window, target))
                {
                    target.UpdateStyles(active.StyleLibrary.Snapshot.Presets, e.Preset.Id);
                }
            });
        }
    }

    private void OnApplyStyleRequested(object? sender, LibraryStyleEventArgs e)
    {
        if (session is { } active)
        {
            _ = RunAsync(() => active.Styles.QueueAsync(() => active.Styles.ApplyAsync(e.Preset)));
        }
    }

    private void OnEffectValidationFailed(object? sender, EffectScriptValidationFailedEventArgs e)
    {
        if (session is { IsClosing: false } active)
        {
            EffectScriptErrorReported?.Invoke(active.LogError("Effects", e.Error));
        }
    }

    private void OnUpsertEffectRequested(object? sender, LibraryEffectEventArgs e)
    {
        _ = RunAsync(() => applicationContext.RunEffectOperationAsync(() =>
            applicationContext.EffectScriptLibrary.UpsertAsync(e.Preset), reportError: false), true);
    }

    private void OnDeleteEffectRequested(object? sender, LibraryEffectDeleteEventArgs e)
    {
        RequestPresetDeletion(e.Ids, e.IsDraftOnly, e.DraftId, true);
    }

    private async Task<bool> RunAsync(Func<Task> operation, bool effectOperation = false)
    {
        if (disposed || Window is not { } targetWindow || dialogs is not { } service || windowLifetime is not { } lifetime)
        {
            return false;
        }

        var targetSession = session;
        var token = lifetime.Token;
        targetWindow.ViewModel.RecordOperationError(null);
        try
        {
            await operation();
            return true;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            if (effectOperation)
            {
                ReportEffectError(targetSession, error);
            }
            else if (targetSession is { IsClosing: false })
            {
                targetSession.ShowError(error, presentInline: false);
            }

            if (!token.IsCancellationRequested && ReferenceEquals(Window, targetWindow))
            {
                targetWindow.ViewModel.RecordOperationError(error.Message);
                try
                {
                    await service.ShowOperationErrorAsync("EffectLibrary.Title", error.Message, token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                }
            }
        }
        return false;
    }

    private void ReportEffectError(WorkbenchSession? targetSession, Exception error)
    {
        if (targetSession is { IsClosing: false })
        {
            targetSession.ShowError(error, false, presentInline: false);
            EffectScriptErrorReported?.Invoke(targetSession.LogError("Effects", error));
        }
    }

    private SubtitlePositionMeasurement MeasureDefaultPosition(SubtitleStylePreset preset, string text)
    {
        var document = new ProjectDocument();
        return Rendering.SubtitleStylePositionMeasurer.Measure(preset, document.Width, document.Height,
            text, applicationContext.Fonts.Catalog);
    }

}
