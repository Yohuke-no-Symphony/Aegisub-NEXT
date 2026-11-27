using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using AegiNext.Mcp.Protocol;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Settings.Mcp;

/// <summary>Manages local transcription models and compute settings.</summary>
public sealed class McpSpeechModelSettingsViewModel : ObservableObject, IDisposable
{
    private readonly McpSpeechModelStore store;
    private CancellationTokenSource? transfer;
    private McpSpeechModelChoice? selectedDownloadModel;
    private McpSpeechComputeModeChoice? selectedComputeMode;
    private McpSpeechComputeMode savedComputeMode;
    private string? computeModeErrorDetail;
    private Exception? selectionError;
    private Exception? downloadError;
    private McpSpeechModelOperation operation;
    private McpSpeechTransferProgress transferProgress;
    private bool showAllModels;
    private bool rebuildingModels;
    private bool rebuildingDownloadModels;
    private bool downloadDialogOpen;
    private bool uninstallError;
    private bool disposed;

    /// <summary>Uses the models installed under the application's preferences directory.</summary>
    public McpSpeechModelSettingsViewModel(string preferencesDirectory)
    {
        store = new(preferencesDirectory);
        ActivateCommand = new AsyncRelayCommand<McpSpeechModelChoice>(ActivateAsync, CanActivate);
        UninstallCommand = new AsyncRelayCommand<McpSpeechModelChoice>(UninstallAsync, CanUninstall);
        SaveComputeModeCommand = new AsyncRelayCommand(SaveComputeModeAsync, CanSaveComputeMode);
        RefreshModelStatus();
        RefreshComputeMode();
    }

    internal IAsyncRelayCommand<McpSpeechModelChoice> ActivateCommand { get; }
    public IAsyncRelayCommand<McpSpeechModelChoice> UninstallCommand { get; }
    public IAsyncRelayCommand SaveComputeModeCommand { get; }
    public IReadOnlyList<McpSpeechComputeModeChoice> ComputeModes { get; } =
    [
        new(McpSpeechComputeMode.AUTO, "Settings.McpSpeechComputeAuto"),
        new(McpSpeechComputeMode.CPU, "Settings.McpSpeechComputeCpu"),
        new(McpSpeechComputeMode.GPU, "Settings.McpSpeechComputeGpu")
    ];

    public IReadOnlyList<McpSpeechModelChoice> Models { get; private set; } = [];
    public McpSpeechModelChoice? SelectedModel { get; private set; }
    public string ModelPlaceholder => Localization.Get(Models.Count == 0
        ? "Settings.McpSpeechNoInstalledModels"
        : "Settings.McpSpeechModelMissing");
    public IReadOnlyList<McpSpeechModelChoice> DownloadModels { get; private set; } = [];
    public bool HasInstalledModels => Models.Count > 0;
    public bool HasDownloadModels => DownloadModels.Count > 0;

    public bool CanOpenDownloadDialog => !disposed && !downloadDialogOpen && !IsBusy;
    public bool CanSelectModel => CanOpenDownloadDialog && HasInstalledModels;
    public bool CanPrepareDownload => !disposed && downloadDialogOpen && !IsBusy;
    public bool CanDownload => CanPrepareDownload && SelectedDownloadModel is { } choice && DownloadModels.Contains(choice);
    public bool IsBusy => transfer is not null;
    public bool IsActivating => IsBusy && operation == McpSpeechModelOperation.ACTIVATE;
    public bool IsPreparingDownload => IsBusy && operation == McpSpeechModelOperation.PREPARE;
    public bool IsWaitingForDownload => IsPreparingDownload && Progress <= 0;
    public string? Error => FormatError(selectionError);
    public string? DownloadError => uninstallError && downloadError is not null
        ? Localization.Format("Settings.McpSpeechUninstallFailed", downloadError.Message)
        : FormatError(downloadError);
    public string CloseDialogLabel => Localization.Get(IsBusy ? "Workbench.Cancel" : "Settings.McpSpeechCloseDialog");

    public string? ComputeModeError => computeModeErrorDetail is null ? null
        : Localization.Format("Settings.McpSpeechComputeModeFailed", computeModeErrorDetail);

    public McpSpeechComputeModeChoice? SelectedComputeMode
    {
        get => selectedComputeMode;
        set
        {
            if (value is not null && SetProperty(ref selectedComputeMode, value))
            {
                SaveComputeModeCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public McpSpeechModelChoice? SelectedDownloadModel
    {
        get => selectedDownloadModel;
        set
        {
            if (downloadDialogOpen && !rebuildingDownloadModels && SetProperty(ref selectedDownloadModel, value))
            {
                OnPropertyChanged(nameof(CanDownload));
            }
        }
    }

    public bool ShowAllModels
    {
        get => showAllModels;
        set
        {
            if (downloadDialogOpen && SetProperty(ref showAllModels, value))
            {
                RefreshDownloadModels();
            }
        }
    }

    public double Progress => transferProgress.Percent;
    public string TransferStatus
    {
        get
        {
            if (transferProgress.TotalBytes <= 0)
            {
                return Localization.Get("Settings.McpSpeechPreparing");
            }

            var rate = transferProgress.BytesPerSecond;
            var speed = rate >= 1_000_000d
                ? Localization.Format("Settings.McpSpeechSpeedMb", rate / 1_000_000d)
                : Localization.Format("Settings.McpSpeechSpeedKb", rate / 1_000d);
            return Localization.Format("Settings.McpSpeechTransferStatus", Progress,
                McpSpeechModelChoice.FormatSize(transferProgress.BytesTransferred),
                McpSpeechModelChoice.FormatSize(transferProgress.TotalBytes), speed);
        }
    }

    /// <summary>Refreshes labels while retaining model selections and the compute mode.</summary>
    public void RefreshLanguage()
    {
        OnPropertyChanged(nameof(ModelPlaceholder));
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(DownloadError));
        OnPropertyChanged(nameof(CloseDialogLabel));
        OnPropertyChanged(nameof(TransferStatus));
        OnPropertyChanged(nameof(ComputeModeError));
        foreach (var model in Models.Concat(DownloadModels))
        {
            model.RefreshLanguage();
        }

        foreach (var mode in ComputeModes)
        {
            mode.RefreshLanguage();
        }
    }

    internal void RefreshModelStatus()
    {
        if (disposed)
        {
            return;
        }
        try
        {
            var installed = McpSpeechModelCatalog.Models.Where(store.IsPresent).Concat(store.ReadLocalModels())
                .Select(model => new McpSpeechModelChoice(model)).ToArray();
            var activeId = store.ReadActiveModel()?.Id;
            rebuildingModels = true;
            try
            {
                Models = installed;
                SelectedModel = installed.FirstOrDefault(choice => choice.Model.Id == activeId);
                OnPropertyChanged(nameof(Models));
                OnPropertyChanged(nameof(SelectedModel));
                OnPropertyChanged(nameof(ModelPlaceholder));
                OnPropertyChanged(nameof(HasInstalledModels));
                OnPropertyChanged(nameof(CanSelectModel));
                UninstallCommand.NotifyCanExecuteChanged();
            }
            finally
            {
                rebuildingModels = false;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ShowError(exception, McpSpeechModelOperation.ACTIVATE);
        }
    }

    internal void RefreshComputeMode()
    {
        if (disposed || SaveComputeModeCommand.IsRunning)
        {
            return;
        }

        try
        {
            var preserveDraft = SelectedComputeMode is { } draft && draft.Mode != savedComputeMode;
            savedComputeMode = store.ReadComputeMode();
            if (!preserveDraft)
            {
                SelectedComputeMode = ComputeModes.Single(choice => choice.Mode == savedComputeMode);
            }
            SetComputeModeError(null);
            SaveComputeModeCommand.NotifyCanExecuteChanged();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SelectedComputeMode ??= ComputeModes[0];
            SetComputeModeError(exception.Message);
        }
    }

    private bool CanSaveComputeMode() =>
        !disposed && SelectedComputeMode is { } draft && draft.Mode != savedComputeMode;

    private async Task SaveComputeModeAsync(CancellationToken cancellationToken)
    {
        var draft = SelectedComputeMode?.Mode ?? savedComputeMode;
        if (disposed || draft == savedComputeMode)
        {
            return;
        }

        SetComputeModeError(null);
        try
        {
            await store.SaveComputeModeAsync(draft, cancellationToken);
            savedComputeMode = draft;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (!disposed)
            {
                SetComputeModeError(exception.Message);
            }
        }
        finally
        {
            SaveComputeModeCommand.NotifyCanExecuteChanged();
        }
    }

    private void SetComputeModeError(string? detail) =>
        SetProperty(ref computeModeErrorDetail, detail, nameof(ComputeModeError));

    internal bool TryOpenDownloadDialog()
    {
        if (!CanOpenDownloadDialog)
        {
            return false;
        }

        downloadDialogOpen = true;
        showAllModels = false;
        selectedDownloadModel = null;
        ShowError(null, McpSpeechModelOperation.PREPARE);
        RefreshModelStatus();
        RefreshDownloadModels();
        RefreshTransferState();
        return true;
    }

    internal void CloseDownloadDialog()
    {
        if (!downloadDialogOpen)
        {
            return;
        }
        downloadDialogOpen = false;
        transfer?.Cancel();
        DownloadModels = [];
        selectedDownloadModel = null;
        OnPropertyChanged(nameof(DownloadModels));
        OnPropertyChanged(nameof(HasDownloadModels));
        OnPropertyChanged(nameof(SelectedDownloadModel));
        RefreshTransferState();
    }

    internal Task<bool> DownloadAsync()
    {
        return CanDownload && SelectedDownloadModel is { } choice
            ? RunAsync((report, token) => store.DownloadAsync(choice.Model, report, token), McpSpeechModelOperation.PREPARE)
            : Task.FromResult(false);
    }

    internal Task<bool> ImportAsync(string path)
    {
        return CanPrepareDownload
            ? RunAsync((report, token) => store.ImportAsync(path, report, token), McpSpeechModelOperation.PREPARE)
            : Task.FromResult(false);
    }

    internal void ShowImportError(Exception exception)
    {
        if (!disposed && downloadDialogOpen)
        {
            ShowError(exception, McpSpeechModelOperation.PREPARE);
        }
    }

    private bool CanActivate(McpSpeechModelChoice? choice)
    {
        return !rebuildingModels && CanSelectModel && choice is not null && choice != SelectedModel && Models.Contains(choice);
    }

    private async Task ActivateAsync(McpSpeechModelChoice? choice)
    {
        if (choice is not null && CanActivate(choice))
        {
            await RunAsync((_, token) => store.ActivateAsync(choice.Model, token), McpSpeechModelOperation.ACTIVATE);
        }
    }

    private bool CanUninstall(McpSpeechModelChoice? choice)
    {
        return CanPrepareDownload && choice is not null && Models.Contains(choice);
    }

    private async Task UninstallAsync(McpSpeechModelChoice? choice)
    {
        if (choice is not null && CanUninstall(choice))
        {
            await RunAsync((_, token) => store.UninstallAsync(choice.Model, token), McpSpeechModelOperation.UNINSTALL);
        }
    }

    private async Task<bool> RunAsync(Func<IProgress<McpSpeechTransferProgress>?, CancellationToken, Task> prepare,
        McpSpeechModelOperation kind)
    {
        using var request = new CancellationTokenSource();
        var token = request.Token;
        operation = kind;
        transfer = request;
        ShowError(null, kind);
        UpdateProgress(default);
        RefreshTransferState();
        try
        {
            IProgress<McpSpeechTransferProgress>? report = kind == McpSpeechModelOperation.PREPARE
                ? new Progress<McpSpeechTransferProgress>(value =>
                {
                    if (!disposed && !token.IsCancellationRequested && token == transfer?.Token)
                    {
                        UpdateProgress(value);
                    }
                })
                : null;
            await prepare(report, token);
            var prepared = !disposed && !token.IsCancellationRequested;
            if (prepared && kind != McpSpeechModelOperation.ACTIVATE)
            {
                ShowError(null, McpSpeechModelOperation.ACTIVATE);
            }
            return prepared;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or
            HttpRequestException or TimeoutException or McpOperationException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            if (!disposed && !token.IsCancellationRequested)
            {
                ShowError(exception, kind);
            }
            return false;
        }
        finally
        {
            transfer = null;
            if (!disposed)
            {
                RefreshModelStatus();
                if (downloadDialogOpen)
                {
                    RefreshDownloadModels();
                }
                RefreshTransferState();
            }
        }
    }

    private void UpdateProgress(McpSpeechTransferProgress value)
    {
        if (SetProperty(ref transferProgress, value, nameof(Progress)))
        {
            OnPropertyChanged(nameof(IsWaitingForDownload));
            OnPropertyChanged(nameof(TransferStatus));
        }
    }

    private void RefreshDownloadModels()
    {
        var selection = SelectedDownloadModel?.Model.Id ?? McpSpeechModelCatalog.Default.Id;
        var available = McpSpeechModelCatalog.Models.Where(model => !store.IsPresent(model))
            .Select(model => new McpSpeechModelChoice(model)).ToArray();
        var featured = available.Where(choice => choice.Model.Featured).ToArray();
        var choices = ShowAllModels || featured.Length == 0 ? available : featured;
        rebuildingDownloadModels = true;
        try
        {
            DownloadModels = choices;
            selectedDownloadModel = choices.FirstOrDefault(choice => choice.Model.Id == selection)
                ?? choices.FirstOrDefault();
            OnPropertyChanged(nameof(DownloadModels));
            OnPropertyChanged(nameof(HasDownloadModels));
            OnPropertyChanged(nameof(SelectedDownloadModel));
        }
        finally
        {
            rebuildingDownloadModels = false;
        }
        OnPropertyChanged(nameof(CanDownload));
    }

    private void RefreshTransferState()
    {
        OnPropertyChanged(nameof(CanOpenDownloadDialog));
        OnPropertyChanged(nameof(CanSelectModel));
        OnPropertyChanged(nameof(CanPrepareDownload));
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsActivating));
        OnPropertyChanged(nameof(IsPreparingDownload));
        OnPropertyChanged(nameof(IsWaitingForDownload));
        OnPropertyChanged(nameof(CloseDialogLabel));
        UninstallCommand.NotifyCanExecuteChanged();
    }

    private void ShowError(Exception? exception, McpSpeechModelOperation kind)
    {
        if (kind == McpSpeechModelOperation.ACTIVATE)
        {
            selectionError = exception;
            OnPropertyChanged(nameof(Error));
            return;
        }

        downloadError = exception;
        uninstallError = kind == McpSpeechModelOperation.UNINSTALL;
        OnPropertyChanged(nameof(DownloadError));
    }

    private static string? FormatError(Exception? exception)
    {
        return exception switch
        {
            null => null,
            InvalidDataException => Localization.Get("Settings.McpSpeechInvalidModel"),
            McpOperationException { Code: "speech_runtime_unavailable" } => Localization.Get("Settings.McpSpeechRuntimeUnavailable"),
            TimeoutException => Localization.Get("Settings.McpSpeechTimeout"),
            _ => Localization.Format("Settings.McpSpeechFailed", exception.Message)
        };
    }

    /// <inheritdoc />
    public void Dispose()
    {
        disposed = true;
        transfer?.Cancel();
        SaveComputeModeCommand.Cancel();
        SaveComputeModeCommand.NotifyCanExecuteChanged();
        RefreshTransferState();
    }
}
