using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using AegiNext.Mcp.Protocol;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Settings.Mcp;

/// <summary>Installs and selects the model used for local speech transcription.</summary>
public sealed class McpSpeechModelSettingsViewModel : ObservableObject, IDisposable
{
    private readonly McpSpeechModelStore store;
    private CancellationTokenSource? transfer;
    private McpSpeechModelChoice? selectedModel;
    private McpSpeechModel? activeModel;
    private IReadOnlyList<McpSpeechModel> localModels = [];
    private string? errorKey;
    private string? errorDetail;
    private double progress;
    private bool showAllModels;
    private bool rebuildingChoices;
    private bool disposed;

    /// <summary>Uses the models installed under the current application's preferences directory.</summary>
    public McpSpeechModelSettingsViewModel(string preferencesDirectory)
    {
        store = new(preferencesDirectory);
        DownloadCommand = new AsyncRelayCommand(() => ApplySelectionAsync(download: true), () => CanInstall && CanDownloadSelection);
        ActivateCommand = new AsyncRelayCommand(() => ApplySelectionAsync(download: false), () => CanInstall && CanActivateSelection);
        CancelCommand = new RelayCommand(() => transfer?.Cancel(), () => IsBusy);
        RefreshModelStatus();
    }

    public IAsyncRelayCommand DownloadCommand { get; }
    public IAsyncRelayCommand ActivateCommand { get; }
    public IRelayCommand CancelCommand { get; }
    public IReadOnlyList<McpSpeechModelChoice> Models { get; private set; } = [];
    public bool CanInstall => !IsBusy && !disposed;
    public bool IsBusy => transfer is not null;
    public bool CanDownloadSelection => SelectedModel is { Model.IsLocal: false };
    public bool CanActivateSelection => SelectedModel is { IsInstalled: true } choice && choice.Model.Id != activeModel?.Id;
    public bool IsRuntimeUnavailable => McpWhisperRuntime.FindExecutable() is null;
    public string Status => activeModel is { } model ? Localization.Format("Settings.McpSpeechModelPresent", model.DisplayName)
        : Localization.Get("Settings.McpSpeechModelMissing");
    public string? Error => errorKey is null ? null : errorDetail is null ? Localization.Get(errorKey) : Localization.Format(errorKey, errorDetail);

    public McpSpeechModelChoice? SelectedModel
    {
        get => selectedModel;
        set
        {
            if (!rebuildingChoices && SetProperty(ref selectedModel, value))
            {
                RefreshActions();
            }
        }
    }

    public bool ShowAllModels
    {
        get => showAllModels;
        set
        {
            if (SetProperty(ref showAllModels, value))
            {
                RefreshChoices();
            }
        }
    }

    public double Progress
    {
        get => progress;
        private set => SetProperty(ref progress, value);
    }

    /// <summary>Updates labels while preserving the selected model.</summary>
    public void RefreshLanguage()
    {
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Error));
        foreach (var model in Models)
        {
            model.RefreshLanguage();
        }
    }

    internal Task ImportAsync(string path) => RunAsync((report, token) => store.ImportAsync(path, report, token));

    internal void RefreshModelStatus(string? preferredId = null)
    {
        try
        {
            var current = store.ReadActiveModel();
            activeModel = current is not null && store.IsPresent(current) ? current : null;
            localModels = store.ReadLocalModels();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ShowImportError(exception);
        }

        OnPropertyChanged(nameof(Status));
        RefreshChoices(preferredId);
    }

    internal void ShowImportError(Exception exception)
    {
        errorKey = exception switch
        {
            InvalidDataException => "Settings.McpSpeechInvalidModel",
            McpOperationException { Code: "speech_runtime_unavailable" } => "Settings.McpSpeechRuntimeUnavailable",
            TimeoutException => "Settings.McpSpeechTimeout",
            _ => "Settings.McpSpeechFailed"
        };
        errorDetail = errorKey == "Settings.McpSpeechFailed" ? exception.Message : null;
        OnPropertyChanged(nameof(Error));
    }

    private Task ApplySelectionAsync(bool download)
    {
        if (SelectedModel is not { } choice)
        {
            return Task.CompletedTask;
        }

        return RunAsync(async (report, token) =>
        {
            if (download)
            {
                await store.DownloadAsync(choice.Model, report, token);
            }
            else
            {
                await store.ActivateAsync(choice.Model, token);
            }
            return choice.Model;
        });
    }

    private async Task RunAsync(Func<IProgress<double>?, CancellationToken, Task<McpSpeechModel>> prepare)
    {
        if (!CanInstall)
        {
            return;
        }

        using var request = new CancellationTokenSource();
        transfer = request;
        errorKey = null;
        errorDetail = null;
        Progress = 0;
        RefreshTransferState();
        McpSpeechModel? activated = null;
        try
        {
            activated = await prepare(new Progress<double>(value =>
            {
                if (ReferenceEquals(transfer, request))
                {
                    Progress = value * 100;
                }
            }), request.Token);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or
            HttpRequestException or TimeoutException or McpOperationException or System.ComponentModel.Win32Exception)
        {
            if (!disposed)
            {
                ShowImportError(exception);
            }
        }
        finally
        {
            transfer = null;
            if (!disposed)
            {
                RefreshModelStatus(activated?.Id);
                RefreshTransferState();
            }
        }
    }

    private void RefreshChoices(string? preferredId = null)
    {
        var selection = preferredId ?? SelectedModel?.Model.Id ?? activeModel?.Id;
        var choices = McpSpeechModelCatalog.Models.Concat(localModels)
            .Select(model => new McpSpeechModelChoice(model, store.IsPresent(model)))
            .Where(choice => ShowAllModels || choice.Model.Featured || choice.IsInstalled)
            .ToArray();
        rebuildingChoices = true;
        try
        {
            Models = choices;
            OnPropertyChanged(nameof(Models));
            selectedModel = choices.FirstOrDefault(choice => choice.Model.Id == selection)
                ?? choices.FirstOrDefault(choice => choice.Model.Id == activeModel?.Id)
                ?? choices.First(choice => choice.Model == McpSpeechModelCatalog.Default);
            OnPropertyChanged(nameof(SelectedModel));
        }
        finally
        {
            rebuildingChoices = false;
        }
        RefreshActions();
    }

    private void RefreshActions()
    {
        OnPropertyChanged(nameof(CanActivateSelection));
        OnPropertyChanged(nameof(CanDownloadSelection));
        DownloadCommand.NotifyCanExecuteChanged();
        ActivateCommand.NotifyCanExecuteChanged();
    }

    private void RefreshTransferState()
    {
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(IsBusy));
        RefreshActions();
        CancelCommand.NotifyCanExecuteChanged();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        disposed = true;
        transfer?.Cancel();
        RefreshTransferState();
    }
}
