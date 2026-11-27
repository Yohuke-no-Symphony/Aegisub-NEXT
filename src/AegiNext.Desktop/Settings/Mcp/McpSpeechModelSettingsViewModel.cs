using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Settings.Mcp;

/// <summary>Installs and reports the local speech transcription model.</summary>
public sealed class McpSpeechModelSettingsViewModel : ObservableObject, IDisposable
{
    private readonly McpSpeechModelStore store;
    private CancellationTokenSource? transfer;
    private string? error;
    private double progress;
    private bool disposed;

    /// <summary>Uses the model installed under the current application's preferences directory.</summary>
    public McpSpeechModelSettingsViewModel(string preferencesDirectory)
    {
        store = new(preferencesDirectory);
        DownloadCommand = new AsyncRelayCommand(() => InstallAsync((report, token) =>
            store.DownloadAsync(McpSpeechModelCatalog.Default, report, token)), () => CanInstall);
        CancelCommand = new RelayCommand(() => transfer?.Cancel(), () => IsBusy);
    }

    public IAsyncRelayCommand DownloadCommand { get; }
    public IRelayCommand CancelCommand { get; }
    public bool CanInstall => !IsBusy && !disposed;
    public bool IsBusy => transfer is not null;
    public bool IsRuntimeUnavailable => McpMediaTools.FindWhisperExecutable() is null;
    public string Status => error is { } detail ? Localization.Format("Settings.McpSpeechFailed", detail)
        : Localization.Get(IsBusy ? "Settings.McpSpeechPreparing"
            : store.ReadActiveModel() is { } model && store.IsPresent(model)
                ? "Settings.McpSpeechModelPresent" : "Settings.McpSpeechModelMissing");

    public double Progress
    {
        get => progress;
        private set => SetProperty(ref progress, value);
    }

    /// <summary>Updates the current message after changing languages.</summary>
    public void RefreshLanguage() => OnPropertyChanged(nameof(Status));

    internal Task ImportAsync(string path) => InstallAsync((report, token) => store.ImportAsync(path, report, token));

    internal void RefreshModelStatus() => OnPropertyChanged(nameof(Status));

    internal void ShowImportError(Exception exception)
    {
        error = exception.Message;
        OnPropertyChanged(nameof(Status));
    }

    private async Task InstallAsync(Func<IProgress<double>?, CancellationToken, Task> install)
    {
        if (!CanInstall)
        {
            return;
        }

        using var request = new CancellationTokenSource();
        transfer = request;
        error = null;
        Progress = 0;
        RefreshTransferState();
        try
        {
            await install(new Progress<double>(value =>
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
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or HttpRequestException or TimeoutException)
        {
            ShowImportError(exception);
        }
        finally
        {
            transfer = null;
            RefreshTransferState();
        }
    }

    private void RefreshTransferState()
    {
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(IsBusy));
        DownloadCommand.NotifyCanExecuteChanged();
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
