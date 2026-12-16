using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Desktop.Settings.SpeechAnalysis;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.EffectLibrary.Voices;

/// <summary>Verifies the selected extractor and manages user-initiated repairs and installations.</summary>
public sealed class VoiceExtractorViewModel : ObservableObject, IDisposable
{
    private SpeakerModelStore? store;
    private SpeakerModelPackage? package;
    private CancellationTokenSource? operation;
    private McpSpeechTransferProgress progress;
    private bool damaged;
    private bool transferring;
    private bool disposed;
    private string? errorKey;
    private string? errorDetail;

    internal VoiceExtractorViewModel()
    {
        DownloadCommand = new AsyncRelayCommand(() => Start(false), () => CanInstall);
        ImportCommand = new AsyncRelayCommand(() => Start(true), () => CanInstall && ChooseFile is not null);
        CancelCommand = new RelayCommand(() => operation?.Cancel(), () => IsTransferring);
        ManageCommand = new AsyncRelayCommand(() => Manage!(), () => !IsBusy && !disposed && Manage is not null);
    }

    internal event Action? Changed;
    internal Action? Installed { get; set; }
    internal Func<Task<string?>>? ChooseFile { get; set; }
    internal Func<Task>? Manage { get; set; }
    internal Task Completion { get; private set; } = Task.CompletedTask;
    internal SpeakerModelPackage? VerifiedPackage => IsReady ? package : null;
    public IAsyncRelayCommand DownloadCommand { get; }
    public IAsyncRelayCommand ImportCommand { get; }
    public IRelayCommand CancelCommand { get; }
    public IAsyncRelayCommand ManageCommand { get; }
    public bool IsReady { get; private set; }
    public bool IsBusy => operation is not null;
    public bool IsTransferring => IsBusy && transferring;
    public bool CanInstall => !disposed && !IsReady && !IsBusy && package is not null;
    public string Name => package?.Name ?? Localization.Get("Settings.SpeakerModelsNone");
    public string Size => package is null ? string.Empty : FileSizeFormatter.Format(package.ByteLength);
    public string DownloadLabel => Localization.Get(damaged ? "EffectLibrary.VoiceRepair" :
        errorKey is not null ? "EffectLibrary.VoiceRetryDownload" : "EffectLibrary.VoiceDownloadRequired");
    public double Progress => progress.Percent;
    public bool IsIndeterminate => progress.TotalBytes <= 0;
    public string? Error => errorKey is null ? null : Localization.Format(errorKey, errorDetail ?? string.Empty);
    public bool HasError => errorKey is not null;
    public string Status => IsBusy
        ? IsTransferring ? progress.TotalBytes > 0 ? SpeechModelManagerViewModel.FormatTransferProgress(progress)
            : Localization.Get("Settings.SpeakerModelsTransferring")
            : Localization.Get("Settings.SpeakerModelsVerifying")
        : Localization.Get(IsReady ? "EffectLibrary.VoiceReady" : damaged ? "EffectLibrary.VoiceDamaged" :
            "EffectLibrary.VoiceNotInstalled");

    internal void Attach(SpeakerModelStore modelStore)
    {
        store = modelStore;
        RefreshLanguage();
    }

    internal Task RefreshAsync() => Start(null);

    private Task Start(bool? local)
    {
        if (disposed || store is null || IsBusy)
        {
            return Completion;
        }
        Completion = RunAsync(store, local);
        return Completion;
    }

    private async Task RunAsync(SpeakerModelStore models, bool? local)
    {
        using var request = new CancellationTokenSource();
        var token = request.Token;
        operation = request;
        transferring = local.HasValue;
        progress = default;
        IsReady = false;
        errorKey = null;
        errorDetail = null;
        RefreshLanguage();
        Changed?.Invoke();
        try
        {
            if (local.HasValue && package is { } target)
            {
                string[]? paths = null;
                if (local.Value)
                {
                    if (await ChooseFile!().WaitAsync(token) is not { } path)
                    {
                        return;
                    }
                    paths = [path];
                }
                var report = new Progress<McpSpeechTransferProgress>(value =>
                {
                    if (!disposed && ReferenceEquals(request, operation) && IsTransferring &&
                        !token.IsCancellationRequested && value.BytesTransferred >= progress.BytesTransferred)
                    {
                        progress = value;
                        NotifyProgress();
                    }
                });
                await Task.Run(() => SpeechModelManagerViewModel.TransferSpeakerAsync(models, target, paths, report, token), token);
                Installed?.Invoke();
                transferring = false;
                RefreshLanguage();
            }

            var preferred = models.ReadPreferred(SpeakerModelKind.EMBEDDING);
            do
            {
                package = preferred ?? models.Catalog.FirstOrDefault(item => item.Kind == SpeakerModelKind.EMBEDDING);
                damaged = package is not null && models.HasFiles(package);
                OnPropertyChanged(nameof(Name));
                OnPropertyChanged(nameof(Size));
                if (!damaged || package is null)
                {
                    return;
                }
                await models.VerifyAsync(package, token);
                token.ThrowIfCancellationRequested();
                preferred = models.ReadPreferred(SpeakerModelKind.EMBEDDING);
            }
            while (preferred is not null && preferred != package);
            IsReady = preferred == package;
            damaged = false;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or
            HttpRequestException or TimeoutException or NotSupportedException or ArgumentException)
        {
            errorKey = SpeechModelManagerViewModel.GetErrorKey(error, isWhisper: false, removing: false);
            errorDetail = error.Message;
        }
        finally
        {
            operation = null;
            if (!disposed)
            {
                RefreshLanguage();
                Changed?.Invoke();
            }
        }
    }

    private void NotifyProgress()
    {
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(IsIndeterminate));
    }

    internal void RefreshLanguage()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Size));
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsTransferring));
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(DownloadLabel));
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(HasError));
        NotifyProgress();
        DownloadCommand.NotifyCanExecuteChanged();
        ImportCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        ManageCommand.NotifyCanExecuteChanged();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        disposed = true;
        operation?.Cancel();
        Installed = null;
        ChooseFile = null;
        Manage = null;
    }
}
