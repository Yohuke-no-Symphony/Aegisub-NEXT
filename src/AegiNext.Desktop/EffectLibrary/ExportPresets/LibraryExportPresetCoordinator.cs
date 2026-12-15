using System.Collections.Immutable;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Workspace;
using AegiNext.Export.Presets;

namespace AegiNext.Desktop.EffectLibrary.ExportPresets;

internal sealed class LibraryExportPresetCoordinator : IDisposable
{
    private readonly DesktopApplicationContext applicationContext;
    private readonly EffectLibraryWindow window;
    private readonly IWorkbenchDialogService dialogs;
    private readonly WorkbenchSession? session;
    private readonly CancellationTokenSource cancellation = new();
    private bool activeOperation;
    private bool disposed;

    internal LibraryExportPresetCoordinator(DesktopApplicationContext applicationContext,
        EffectLibraryWindow window, IWorkbenchDialogService dialogs, WorkbenchSession? session)
    {
        this.applicationContext = applicationContext;
        this.window = window;
        this.dialogs = dialogs;
        this.session = session;
        var viewModel = window.ViewModel.ExportPresets;
        var token = cancellation.Token;
        viewModel.PromptNameAsync = (suggestion, validate) => dialogs.PromptLibraryNameAsync("Settings.NewExportPreset",
            "Settings.Name", suggestion, validate, token);
        viewModel.SaveDraftAsync = SaveAsync;
        viewModel.ConfirmLeaveAsync = ConfirmLeaveAsync;
        viewModel.CaptureRequested += OnCaptureRequested;
        viewModel.ExportRequested += OnExportRequested;
        viewModel.DeleteRequested += OnDeleteRequested;
        applicationContext.ExportPresetsChanged += OnPresetsChanged;
        applicationContext.BusyChanged += OnBusyChanged;
        viewModel.UpdatePresets(applicationContext.ExportPresetLibrary.Snapshot.Presets);
        RefreshAvailability();
    }

    internal Task Completion { get; private set; } = Task.CompletedTask;

    /// <summary>Cancel the interaction waiting of the current window and release the shared event. The committed atomic library operations will be handled by the task service.</summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        cancellation.Cancel();
        var viewModel = window.ViewModel.ExportPresets;
        viewModel.PromptNameAsync = null;
        viewModel.SaveDraftAsync = null;
        viewModel.ConfirmLeaveAsync = null;
        viewModel.CaptureRequested -= OnCaptureRequested;
        viewModel.ExportRequested -= OnExportRequested;
        viewModel.DeleteRequested -= OnDeleteRequested;
        applicationContext.ExportPresetsChanged -= OnPresetsChanged;
        applicationContext.BusyChanged -= OnBusyChanged;
        cancellation.Dispose();
    }

    private Task<bool> SaveAsync(VideoExportPreset preset)
    {
        return RunAsync(async token =>
        {
            await applicationContext.RunExportPresetOperationAsync(() =>
                applicationContext.ExportPresetLibrary.UpsertAsync(preset, CancellationToken.None), reportError: false);
            if (!disposed)
            {
                window.ViewModel.ExportPresets.SearchText = string.Empty;
                window.ViewModel.ExportPresets.UpdatePresets(applicationContext.ExportPresetLibrary.Snapshot.Presets, preset.Id);
            }
        });
    }

    private async Task<int> ConfirmLeaveAsync()
    {
        if (disposed)
        {
            return 2;
        }

        var token = cancellation.Token;
        try
        {
            return await dialogs.ConfirmExportPresetChangesAsync().WaitAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            if (!disposed)
            {
                await ShowErrorAsync(error.Message, token);
            }
        }
        return 2;
    }

    private async void OnCaptureRequested(object? sender, EventArgs e)
    {
        if (disposed || session is not { IsClosing: false } active)
        {
            return;
        }

        window.ViewModel.RecordOperationError(null);
        try
        {
            window.ViewModel.ExportPresets.CaptureFromSettings(active.ViewModel.Export.CaptureSettings(true));
        }
        catch (Exception error)
        {
            await ShowErrorAsync(error.Message, cancellation.Token);
        }
    }

    private async Task ShowErrorAsync(string message, CancellationToken token)
    {
        window.ViewModel.RecordOperationError(message);
        try
        {
            await dialogs.ShowOperationErrorAsync("EffectLibrary.Title", message, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
    }

    private void OnExportRequested(object? sender, LibraryExportPresetsEventArgs e)
    {
        var presets = e.Presets;
        if (presets.IsEmpty)
        {
            return;
        }

        _ = RunAsync(async token =>
        {
            var path = await dialogs.SaveFileAsync("ExportExportPreset", "ExportPresetFiles", ["*.aegiexports"],
                ".aegiexports", "export-presets.aegiexports").WaitAsync(token);
            if (path is not null)
            {
                applicationContext.LibraryPaths.RequireExternalExportPath(path);
                await applicationContext.Tasks.Submit(new LibraryExportPresetExportTask(applicationContext, presets, path)).Completion;
            }
        });
    }

    private void OnDeleteRequested(object? sender, LibraryExportPresetDeleteEventArgs e)
    {
        _ = RunAsync(async token =>
        {
            var names = e.IsDraftOnly
                ? ImmutableArray.Create(window.ViewModel.ExportPresets.Name)
                : e.Ids.Select(id => applicationContext.ExportPresetLibrary.Snapshot.Presets.Single(preset => preset.Id == id).Name).ToImmutableArray();
            if (!await dialogs.ConfirmPresetDeletionAsync(new(names, e.IsDraftOnly), token).WaitAsync(token))
            {
                return;
            }
            token.ThrowIfCancellationRequested();
            if (disposed)
            {
                return;
            }
            if (!e.IsDraftOnly)
            {
                await applicationContext.RunExportPresetOperationAsync(() =>
                    applicationContext.ExportPresetLibrary.RemoveAsync(e.Ids, CancellationToken.None), reportError: false);
            }
            if (!disposed && window.ViewModel.ExportPresets.Draft?.Id is { } current
                && (e.IsDraftOnly ? current == e.DraftId : e.Ids.Contains(current)))
            {
                window.ViewModel.ExportPresets.DiscardDraft();
            }
        });
    }

    private void OnPresetsChanged(object? sender, EventArgs e)
    {
        if (!disposed)
        {
            window.ViewModel.ExportPresets.UpdatePresets(applicationContext.ExportPresetLibrary.Snapshot.Presets);
        }
    }

    private void OnBusyChanged(object? sender, EventArgs e)
    {
        RefreshAvailability();
    }

    private void RefreshAvailability()
    {
        if (!disposed)
        {
            window.ViewModel.ExportPresets.IsBusy = activeOperation || applicationContext.ExportPresetsBusy;
            window.ViewModel.ExportPresets.HasWorkspace = session is { IsClosing: false };
        }
    }

    private Task<bool> RunAsync(Func<CancellationToken, Task> operation)
    {
        if (disposed || activeOperation || applicationContext.ExportPresetsBusy)
        {
            return Task.FromResult(false);
        }

        activeOperation = true;
        RefreshAvailability();
        window.ViewModel.RecordOperationError(null);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Completion = completion.Task;
        return ExecuteAsync(operation, completion, cancellation.Token);
    }

    private async Task<bool> ExecuteAsync(Func<CancellationToken, Task> operation, TaskCompletionSource completion,
        CancellationToken token)
    {
        try
        {
            await operation(token);
            return !disposed;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception error)
        {
            if (!disposed)
            {
                if (session is { IsClosing: false } active)
                {
                    active.LogError("EffectLibrary", error);
                }
                await ShowErrorAsync(error.Message, token);
            }
            return false;
        }
        finally
        {
            activeOperation = false;
            try
            {
                RefreshAvailability();
            }
            finally
            {
                completion.TrySetResult();
            }
        }
    }
}
