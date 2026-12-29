using AegiNext.Application.Speakers;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Inference;
using AegiNext.Mcp.Protocol;
using CommunityToolkit.Mvvm.ComponentModel;
using Material.Icons;

namespace AegiNext.Desktop.Settings.SpeechAnalysis;

/// <summary>Shares catalog, selection, progress and cancellation across the local speech model families.</summary>
public sealed class SpeechModelManagerViewModel : ObservableObject, IDisposable
{
    private const int INSTALLED_TAB = 0;
    private const int AVAILABLE_TAB = 1;
    private readonly McpSpeechModelStore whisper;
    private readonly SpeakerModelStore speakers;
    private readonly bool checkAvailability;
    private readonly Func<McpSpeechModelStore, WhisperAccelerationPackage?> findEncoder;
    private readonly Func<McpSpeechModelStore, WhisperAccelerationPackage, IProgress<McpSpeechTransferProgress>, CancellationToken, Task> installEncoder;
    private readonly Func<IReadOnlyList<SpeakerVoiceProfile>>? voices;
    private readonly Action? embeddingChanged;
    private SpeechModelCategory selectedCategory;
    private SpeechModelEntry? selectedModel;
    private int selectedTab;
    private bool showAllModels;
    private bool dialogOpen;
    private bool rebuildingRows;
    private bool disposed;
    private CancellationTokenSource? operation;
    private CancellationTokenSource? encoderCheck;
    private Task transfer = Task.CompletedTask;
    private Task encoderProbe = Task.CompletedTask;
    private WhisperAccelerationPackage? encoder;
    private McpSpeechTransferProgress progress;
    private string? operationKey;
    private string? errorKey;
    private string? errorDetail;

    internal SpeechModelManagerViewModel(McpSpeechModelStore whisper, SpeakerModelStore speakers,
        Func<IReadOnlyList<SpeakerVoiceProfile>>? voices = null, Action? embeddingChanged = null,
        Func<McpSpeechModelStore, WhisperAccelerationPackage?>? findEncoder = null,
        Func<McpSpeechModelStore, WhisperAccelerationPackage, IProgress<McpSpeechTransferProgress>, CancellationToken, Task>? installEncoder = null)
    {
        this.whisper = whisper;
        this.speakers = speakers;
        this.voices = voices;
        this.embeddingChanged = embeddingChanged;
        this.findEncoder = findEncoder ?? WhisperAccelerationAssets.ForActiveModel;
        checkAvailability = findEncoder is null;
        this.installEncoder = installEncoder ?? WhisperAccelerationAssets.InstallAsync;
        Categories =
        [
            new("Settings.WhisperTranscription", MaterialIconKind.FormatText),
            new("Settings.SpeakerModelsSegmentation", MaterialIconKind.Waveform, SpeakerModelKind.SEGMENTATION),
            new("Settings.SpeakerModelsEmbedding", MaterialIconKind.AccountOutline, SpeakerModelKind.EMBEDDING),
            new("Settings.SpeakerModelsExtraction", MaterialIconKind.Tune, SpeakerModelKind.EXTRACTION),
            new("Settings.SpeakerModelsOverlap", MaterialIconKind.AccountMultiple, SpeakerModelKind.OVERLAP)
        ];
        selectedCategory = Categories[0];
        RefreshCatalog();
    }

    public IReadOnlyList<SpeechModelCategory> Categories { get; }
    public IReadOnlyList<SpeechModelEntry> VisibleModels { get; private set; } = [];
    public bool HasModels => VisibleModels.Count > 0;
    public bool CanOpen => !disposed && !dialogOpen && !IsBusy;
    public bool IsBusy => operation is not null;
    public bool IsIndeterminate => progress.TotalBytes == 0;
    public double Progress => progress.Percent;
    public bool IsAvailableTab => SelectedTab == AVAILABLE_TAB;
    public bool CanShowAllModels => IsAvailableTab && selectedCategory.IsWhisper;
    public bool CanDownload => CanManage && IsAvailableTab && selectedModel is not null &&
        selectedModel.Speaker is not { CanDownload: false };
    public bool ShowSondImportHint => IsAvailableTab && selectedCategory.SpeakerKind == SpeakerModelKind.OVERLAP && HasModels;
    public bool CanInstallEncoder => CanManage && !IsAvailableTab && selectedCategory.IsWhisper && encoder is not null;
    public bool CanImport => CanManage && IsAvailableTab && (selectedCategory.IsWhisper || selectedModel is not null);
    public string EmptyMessage => Localization.Get(IsAvailableTab ? "Settings.McpSpeechNoAvailableModels" : "Settings.SpeechModelsEmptyInstalled");
    public string? Error => errorKey is null ? null : Localization.Format(errorKey, errorDetail ?? string.Empty);
    public bool HasError => errorKey is not null;
    public string CloseLabel => Localization.Get(IsBusy ? "Workbench.Cancel" : "Settings.McpSpeechCloseDialog");
    public string? OperationStatus => operationKey is null ? null : progress.TotalBytes == 0
        ? Localization.Get(operationKey)
        : FormatTransferProgress(progress);

    internal static string FormatTransferProgress(McpSpeechTransferProgress progress) =>
        Localization.Format("Settings.McpSpeechTransferStatus", progress.Percent, FileSizeFormatter.Format(progress.BytesTransferred),
            FileSizeFormatter.Format(progress.TotalBytes), progress.BytesPerSecond >= 1_000_000d
                ? Localization.Format("Settings.McpSpeechSpeedMb", progress.BytesPerSecond / 1_000_000d)
                : Localization.Format("Settings.McpSpeechSpeedKb", progress.BytesPerSecond / 1_000d));

    internal Task Completion => Task.WhenAll(transfer, encoderProbe);
    internal string DirectoryPath
    {
        get
        {
            if (selectedCategory.IsWhisper)
            {
                return whisper.DirectoryPath;
            }
            var applicationModel = speakers.Catalog.FirstOrDefault(package =>
                package.Kind == selectedCategory.SpeakerKind && package.InApplicationDirectory);
            if (applicationModel is null)
            {
                return speakers.DirectoryPath;
            }
            // Revealing a missing model must not create a directory that the worker would detect.
            var folder = Path.Combine(speakers.ApplicationModelsDirectory, applicationModel.Id);
            return Directory.Exists(folder) ? folder : speakers.ApplicationModelsDirectory;
        }
    }
    private bool CanManage => !disposed && dialogOpen && !IsBusy;

    public SpeechModelCategory SelectedCategory
    {
        get => selectedCategory;
        set
        {
            if (value is null || !CanManage || !Categories.Contains(value) || !SetProperty(ref selectedCategory, value))
            {
                return;
            }
            selectedModel = null;
            encoderCheck?.Cancel();
            SetError(null);
            RefreshCategory(value);
            SelectDefaultTab();
        }
    }

    public int SelectedTab
    {
        get => selectedTab;
        set
        {
            if (CanManage && value is INSTALLED_TAB or AVAILABLE_TAB && SetProperty(ref selectedTab, value))
            {
                RefreshRows();
            }
        }
    }

    public SpeechModelEntry? SelectedModel
    {
        get => selectedModel;
        set
        {
            if (CanManage && !rebuildingRows && (value is null || VisibleModels.Contains(value)) && SetProperty(ref selectedModel, value))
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
            if (CanManage && CanShowAllModels && SetProperty(ref showAllModels, value))
            {
                RefreshRows();
            }
        }
    }

    internal bool TryOpenDialog()
    {
        if (!CanOpen)
        {
            return false;
        }

        dialogOpen = true;
        selectedCategory = Categories[0];
        selectedModel = null;
        showAllModels = false;
        OnPropertyChanged(nameof(SelectedCategory));
        OnPropertyChanged(nameof(ShowAllModels));
        SetError(null);
        RefreshCatalog();
        SelectDefaultTab();
        RefreshActions();
        return true;
    }

    internal void CloseDialog()
    {
        if (!dialogOpen)
        {
            return;
        }
        dialogOpen = false;
        Cancel();
        RefreshActions();
    }

    internal void Cancel()
    {
        operation?.Cancel();
        encoderCheck?.Cancel();
    }

    internal void SelectInstalledTab() => SelectedTab = INSTALLED_TAB;

    internal Task<bool> DownloadAsync()
    {
        return CanDownload && selectedModel is { } selected
            ? RunAsync(SpeechModelOperation.TRANSFER, (token, report) => selected.Whisper is { } model
                ? whisper.DownloadAsync(model, report, token)
                : TransferSpeakerAsync(speakers, selected.Speaker!, null, report, token))
            : Task.FromResult(false);
    }

    internal WhisperAccelerationPackage? EncoderFor(SpeechModelEntry item) =>
        CanInstallEncoder && item.IsActive && item.Whisper == encoder?.Model && selectedCategory.Installed.Contains(item) ? encoder : null;

    internal Task<bool> InstallEncoderAsync(SpeechModelEntry item, WhisperAccelerationPackage package)
    {
        return EncoderFor(item) == package
            ? RunAsync(SpeechModelOperation.TRANSFER, (token, report) => installEncoder(whisper, package, report, token))
            : Task.FromResult(false);
    }

    internal Task<bool> ImportAsync(SpeechModelEntry? target, IReadOnlyList<string> files)
    {
        if (!CanImport || !ReferenceEquals(target, selectedModel))
        {
            return Task.FromResult(false);
        }
        if (selectedCategory.IsWhisper)
        {
            return files.Count == 1
                ? RunAsync(SpeechModelOperation.TRANSFER, (token, report) => whisper.ImportAsync(files[0], report, token))
                : Task.FromResult(false);
        }
        return target?.Speaker is { } package
            ? RunAsync(SpeechModelOperation.TRANSFER, (token, report) => TransferSpeakerAsync(speakers, package, files, report, token))
            : Task.FromResult(false);
    }

    internal string[] AffectedRoles(SpeechModelEntry item, bool removing)
    {
        if (voices is null || item.Speaker is not { Kind: SpeakerModelKind.EMBEDDING } target ||
            removing && !item.IsActive)
        {
            return [];
        }

        var current = selectedCategory.Installed.FirstOrDefault(entry => entry.IsActive)?.Speaker;
        var next = removing ? selectedCategory.Installed.FirstOrDefault(entry => entry.Speaker != target)?.Speaker : target;
        return voices().Where(role => role.ActiveModel is { } model &&
                SpeakerModelCatalog.IsCompatible(model, current) && !SpeakerModelCatalog.IsCompatible(model, next))
            .Select(role => role.Speaker.Name).ToArray();
    }

    internal Task<bool> ActivateAsync(SpeechModelEntry item)
    {
        return CanRemove(item) && item.CanActivate
            ? RunAsync(SpeechModelOperation.ACTIVATE, (token, _) => item.Whisper is { } model
                ? whisper.ActivateAsync(model, token)
                : speakers.ActivateAsync(item.Speaker!, token))
            : Task.FromResult(false);
    }

    internal bool CanRemove(SpeechModelEntry item) => CanManage && !IsAvailableTab && item.CanUninstall &&
        selectedCategory.Installed.Contains(item);

    internal Task<bool> RemoveAsync(SpeechModelEntry item)
    {
        return CanRemove(item)
            ? RunAsync(SpeechModelOperation.REMOVE, (token, _) => item.Whisper is { } model
                ? whisper.UninstallAsync(model, token)
                : speakers.RemoveAsync(item.Speaker!, token))
            : Task.FromResult(false);
    }

    internal Func<string, Task>? PresentOperationError { get; set; }

    internal Task ShowImportErrorAsync(Exception error)
    {
        return CanManage ? PresentFailureAsync(error, selectedCategory.IsWhisper) : Task.CompletedTask;
    }

    internal static Task TransferSpeakerAsync(SpeakerModelStore speakers, SpeakerModelPackage package, IReadOnlyList<string>? sources,
        IProgress<McpSpeechTransferProgress> report, CancellationToken token)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var speakerProgress = new Progress<long>(bytes => report.Report(new(bytes, package.ByteLength,
            bytes / Math.Max(0.001, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds))));
        return sources is null ? speakers.DownloadAsync(package, speakerProgress, token)
            : speakers.ImportAsync(package, sources, speakerProgress, token);
    }

    private Task<bool> RunAsync(SpeechModelOperation kind, Func<CancellationToken, IProgress<McpSpeechTransferProgress>, Task> work)
    {
        var request = new CancellationTokenSource();
        var task = RunCoreAsync(request, kind, work);
        transfer = task;
        return task;
    }

    private async Task<bool> RunCoreAsync(CancellationTokenSource request, SpeechModelOperation kind,
        Func<CancellationToken, IProgress<McpSpeechTransferProgress>, Task> work)
    {
        using (request)
        {
            var isWhisper = selectedCategory.IsWhisper;
            operation = request;
            operationKey = kind switch
            {
                SpeechModelOperation.ACTIVATE => "Settings.SpeakerModelsVerifying",
                SpeechModelOperation.REMOVE => "Settings.SpeakerModelsRemoving",
                _ => isWhisper ? "Settings.McpSpeechPreparing" : "Settings.SpeakerModelsTransferring"
            };
            SetError(null);
            UpdateProgress(default);
            RefreshActions();
            Exception? failure = null;
            try
            {
                var report = new Progress<McpSpeechTransferProgress>(value =>
                {
                    if (!disposed && !request.IsCancellationRequested && ReferenceEquals(request, operation) &&
                        value.BytesTransferred >= progress.BytesTransferred)
                    {
                        UpdateProgress(value);
                    }
                });
                await Task.Run(() => work(request.Token, report), request.Token);
                if (selectedCategory.SpeakerKind is SpeakerModelKind.EMBEDDING or SpeakerModelKind.SEGMENTATION)
                {
                    embeddingChanged?.Invoke();
                }
                return !request.IsCancellationRequested;
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or
                HttpRequestException or TimeoutException or McpOperationException or ArgumentException or System.ComponentModel.Win32Exception)
            {
                failure = exception;
            }
            finally
            {
                operation = null;
                operationKey = null;
                if (!disposed)
                {
                    RefreshCatalog();
                    RefreshRows();
                    UpdateProgress(default);
                    RefreshActions();
                    await encoderProbe;
                }
            }

            if (!disposed && !request.IsCancellationRequested && failure is not null)
            {
                await PresentFailureAsync(failure, isWhisper, kind == SpeechModelOperation.REMOVE);
            }
            return false;
        }
    }

    private void RefreshCatalog()
    {
        foreach (var category in Categories)
        {
            RefreshCategory(category);
        }
    }

    private void RefreshCategory(SpeechModelCategory category)
    {
        try
        {
            if (category.SpeakerKind is { } kind)
            {
                var catalog = speakers.Catalog.Where(package => package.Kind == kind).ToArray();
                var installed = catalog.Where(speakers.IsInstalled).ToArray();
                var active = speakers.ReadActive(kind);
                category.RefreshCatalog(installed.Select(model => new SpeechModelEntry(model, true, model == active)).ToArray(),
                    catalog.Except(installed).Select(model => new SpeechModelEntry(model, false)).ToArray());
            }
            else
            {
                var activeId = whisper.ReadActiveModel()?.Id;
                var catalog = McpSpeechModelCatalog.Models;
                var installed = catalog.Where(whisper.IsPresent).ToArray();
                category.RefreshCatalog(installed.Concat(whisper.ReadLocalModels())
                    .Select(model => new SpeechModelEntry(model, true, model.Id == activeId)).ToArray(),
                    catalog.Except(installed).Select(model => new SpeechModelEntry(model, false)).ToArray());
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            category.RefreshCatalog([], []);
            if (ReferenceEquals(category, selectedCategory) && errorKey is null)
            {
                ShowError(exception, category.IsWhisper);
            }
        }
        if (category.IsWhisper)
        {
            encoderCheck?.Cancel();
            encoder = null;
            if (dialogOpen && category == selectedCategory &&
                category.Installed.FirstOrDefault(entry => entry.IsActive) is { Whisper.IsLocal: false } current)
            {
                encoderProbe = Task.WhenAll(encoderProbe, ProbeEncoderAsync(current));
            }
        }
    }

    private async Task<WhisperAccelerationPackage?> FindInstallableEncoderAsync(CancellationToken token)
    {
        var package = findEncoder(whisper);
        if (!checkAvailability || package is null)
        {
            return package;
        }
        var expected = package.Variant == McpWhisperEncoder.COREML
            ? InferenceBackend.CoreML : InferenceBackend.Npu;
        var capability = McpWhisperRuntime.GetCapabilities(whisper).FirstOrDefault(item => item.Backend == expected);
        if (capability?.CanInstall == true)
        {
            return package;
        }
        return capability?.IsAvailable == true &&
            !await WhisperAccelerationAssets.VerifyAsync(whisper, package.Model, package.Variant, token).ConfigureAwait(false)
            ? package : null;
    }

    private async Task ProbeEncoderAsync(SpeechModelEntry current)
    {
        using var check = new CancellationTokenSource();
        encoderCheck = check;
        WhisperAccelerationPackage? package;
        try
        {
            package = await Task.Run(() => FindInstallableEncoderAsync(check.Token), check.Token);
        }
        catch (OperationCanceledException) when (check.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException
                                         or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            return;
        }
        finally
        {
            if (encoderCheck == check)
            {
                encoderCheck = null;
            }
        }
        if (!check.IsCancellationRequested && !disposed && dialogOpen &&
            selectedCategory.Installed.Contains(current) && package?.Model == current.Whisper)
        {
            encoder = package;
            OnPropertyChanged(nameof(CanInstallEncoder));
        }
    }

    private void SelectDefaultTab()
    {
        SetProperty(ref selectedTab, selectedCategory.Installed.Count > 0 ? INSTALLED_TAB : AVAILABLE_TAB, nameof(SelectedTab));
        RefreshRows();
    }

    private void RefreshRows()
    {
        var selection = selectedModel?.Id;
        rebuildingRows = true;
        try
        {
            VisibleModels = IsAvailableTab ? selectedCategory.Available : selectedCategory.Installed;
            if (CanShowAllModels && !ShowAllModels)
            {
                var featured = VisibleModels.Where(model => model.Whisper is { Featured: true }).ToArray();
                if (featured.Length > 0)
                {
                    VisibleModels = featured;
                }
            }
            selectedModel = VisibleModels.FirstOrDefault(item => item.Id == selection)
                ?? (CanShowAllModels ? VisibleModels.FirstOrDefault(item => item.Whisper == McpSpeechModelCatalog.Default) : null)
                ?? (IsAvailableTab ? VisibleModels.FirstOrDefault() : null);
            OnPropertyChanged(nameof(VisibleModels));
            OnPropertyChanged(nameof(SelectedModel));
        }
        finally
        {
            rebuildingRows = false;
        }
        OnPropertyChanged(nameof(HasModels));
        OnPropertyChanged(nameof(IsAvailableTab));
        OnPropertyChanged(nameof(CanShowAllModels));
        OnPropertyChanged(nameof(ShowSondImportHint));
        OnPropertyChanged(nameof(EmptyMessage));
        RefreshActions();
    }

    private void RefreshActions()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanOpen));
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(CanInstallEncoder));
        OnPropertyChanged(nameof(CanImport));
        OnPropertyChanged(nameof(CloseLabel));
    }

    private void UpdateProgress(McpSpeechTransferProgress value)
    {
        progress = value;
        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(IsIndeterminate));
        OnPropertyChanged(nameof(OperationStatus));
    }

    private Task PresentFailureAsync(Exception error, bool isWhisper, bool removing = false)
    {
        var key = GetErrorKey(error, isWhisper, removing);
        if (PresentOperationError is { } present)
        {
            return present(Localization.Format(key, error.Message));
        }
        SetError(key, error.Message);
        return Task.CompletedTask;
    }

    private void ShowError(Exception exception, bool isWhisper)
    {
        SetError(GetErrorKey(exception, isWhisper, removing: false), exception.Message);
    }

    internal static string GetErrorKey(Exception exception, bool isWhisper, bool removing)
    {
        return exception switch
        {
            InvalidDataException => isWhisper ? "Settings.McpSpeechInvalidModel" : "Settings.SpeakerModelsInvalidFiles",
            TimeoutException => isWhisper ? "Settings.McpSpeechTimeout" : "Settings.SpeakerModelsTimedOut",
            McpOperationException { Code: "speech_runtime_unavailable" } => "Settings.McpSpeechRuntimeUnavailable",
            IOException { HResult: 11 or 35 or unchecked((int)0x80070020) } when !isWhisper => "Settings.SpeakerModelsInUse",
            _ => isWhisper ? removing ? "Settings.McpSpeechUninstallFailed" : "Settings.McpSpeechFailed"
                : "Settings.SpeakerModelsFailed"
        };
    }

    private void SetError(string? key, string? detail = null)
    {
        errorKey = key;
        errorDetail = detail;
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(HasError));
    }

    internal void RefreshLanguage()
    {
        foreach (var category in Categories)
        {
            category.RefreshLanguage();
        }
        OnPropertyChanged(nameof(EmptyMessage));
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(OperationStatus));
        OnPropertyChanged(nameof(CloseLabel));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        disposed = true;
        Cancel();
    }
}
