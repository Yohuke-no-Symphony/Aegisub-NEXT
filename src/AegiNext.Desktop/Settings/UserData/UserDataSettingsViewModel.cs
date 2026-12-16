using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Settings.UserData;

/// <summary>Shows storage usage for the active profile and coordinates refreshes with page visibility.</summary>
public sealed class UserDataSettingsViewModel : ObservableObject, IDisposable
{
    private Func<CancellationToken, Task<UserDataUsageSnapshot>>? scan;
    private Func<CancellationToken, Task<(long DeletedBytes, int FailedCount)?>>? clear;
    private CancellationTokenSource? operation;
    private UserDataUsageSnapshot? snapshot;
    private (long DeletedBytes, int FailedCount)? cleanup;
    private string? errorKey;
    private bool active;
    private bool disposed;

    internal UserDataSettingsViewModel()
    {
        RefreshCommand = new(() => Start(UserDataOperation.SCAN), CanRun);
        OpenDirectoryCommand = new(() => Start(UserDataOperation.OPEN_DIRECTORY), CanRun);
        ClearCacheCommand = new(() => Start(UserDataOperation.CLEAR_CACHE),
            () => CanRun() && snapshot?.CacheBytes > 0);
        Rows = CreateRows(UserDataUsageSnapshot.Empty);
    }

    internal Func<DirectoryInfo, Task<bool>>? LaunchDirectoryAsync { get; set; }
    internal Task Completion { get; private set; } = Task.CompletedTask;
    public RelayCommand RefreshCommand { get; }
    public RelayCommand OpenDirectoryCommand { get; }
    public RelayCommand ClearCacheCommand { get; }
    public string DirectoryPath { get; private set; } = string.Empty;
    public bool IsBusy => operation is not null;
    public bool IsLoading => snapshot is null && IsBusy;
    public string TotalSize => snapshot is null ? "—" : FileSizeFormatter.Format(snapshot.TotalBytes);
    public string CacheSize => snapshot is null ? "—" : FileSizeFormatter.Format(snapshot.CacheBytes);
    public IReadOnlyList<UserDataUsageRow> Rows { get; private set; }
    public string? Error => errorKey is not null ? Localization.Get(errorKey)
        : snapshot?.IsIncomplete == true ? Localization.Get("Settings.UserDataIncomplete") : null;
    public bool HasStatus => cleanup.HasValue;
    public string? Status => cleanup switch
    {
        { FailedCount: 0 } result => Localization.Format("Settings.UserDataCleared", FileSizeFormatter.Format(result.DeletedBytes)),
        { } result => Localization.Format("Settings.UserDataPartial", FileSizeFormatter.Format(result.DeletedBytes), result.FailedCount),
        _ => null
    };

    internal void Attach(string directory, Func<CancellationToken, Task<UserDataUsageSnapshot>> scanUsage,
        Func<CancellationToken, Task<(long DeletedBytes, int FailedCount)?>> confirmAndClear)
    {
        DirectoryPath = directory;
        scan = scanUsage;
        clear = confirmAndClear;
        OnPropertyChanged(nameof(DirectoryPath));
        if (active)
        {
            RefreshCommand.Execute(null);
        }
    }

    internal void SetActive(bool value)
    {
        if (disposed || active == value)
        {
            return;
        }
        active = value;
        if (active)
        {
            RefreshCommand.Execute(null);
            return;
        }

        CancelCurrent();
        RefreshAvailability();
    }

    internal void RefreshLanguage()
    {
        Rows = CreateRows(snapshot ?? UserDataUsageSnapshot.Empty);
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(TotalSize));
        OnPropertyChanged(nameof(CacheSize));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(HasStatus));
        OnPropertyChanged(nameof(Error));
    }

    private bool CanRun() => active && !disposed && scan is not null && !IsBusy;

    private void Start(UserDataOperation action)
    {
        if (!CanRun() || action == UserDataOperation.CLEAR_CACHE && snapshot?.CacheBytes is not > 0)
        {
            return;
        }
        var request = new CancellationTokenSource();
        operation = request;
        errorKey = null;
        OnPropertyChanged(nameof(Error));
        RefreshAvailability();
        var current = RunAsync(request, action);
        Completion = Completion.IsCompleted ? current : Task.WhenAll(Completion, current);
    }

    private async Task RunAsync(CancellationTokenSource request, UserDataOperation action)
    {
        var token = request.Token;
        try
        {
            token.ThrowIfCancellationRequested();
            if (action == UserDataOperation.OPEN_DIRECTORY)
            {
                await OpenAsync(token);
                return;
            }

            if (action == UserDataOperation.CLEAR_CACHE)
            {
                var result = await clear!(token);
                token.ThrowIfCancellationRequested();
                if (!result.HasValue)
                {
                    return;
                }
                cleanup = result;
                snapshot = null;
                RefreshAvailability();
                RefreshLanguage();
                action = UserDataOperation.SCAN;
            }
            else
            {
                cleanup = null;
                OnPropertyChanged(nameof(HasStatus));
                OnPropertyChanged(nameof(Status));
            }

            var updated = await scan!(token);
            token.ThrowIfCancellationRequested();
            snapshot = updated;
            RefreshLanguage();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            if (!request.IsCancellationRequested)
            {
                errorKey = action switch
                {
                    UserDataOperation.OPEN_DIRECTORY => "Settings.UserDataOpenFailed",
                    UserDataOperation.CLEAR_CACHE => "Settings.UserDataClearFailed",
                    _ => "Settings.UserDataScanFailed"
                };
                OnPropertyChanged(nameof(Error));
            }
        }
        finally
        {
            if (operation == request)
            {
                operation = null;
                RefreshAvailability();
            }
            request.Dispose();
        }
    }

    private async Task OpenAsync(CancellationToken token)
    {
        var folder = await Task.Run(() => Directory.CreateDirectory(DirectoryPath), token);
        token.ThrowIfCancellationRequested();
        if (!await LaunchDirectoryAsync!(folder) && !token.IsCancellationRequested)
        {
            errorKey = "Settings.UserDataOpenFailed";
            OnPropertyChanged(nameof(Error));
        }
    }

    private void RefreshAvailability()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsLoading));
        RefreshCommand.NotifyCanExecuteChanged();
        ClearCacheCommand.NotifyCanExecuteChanged();
        OpenDirectoryCommand.NotifyCanExecuteChanged();
    }

    private void CancelCurrent()
    {
        var current = operation;
        operation = null;
        current?.Cancel();
    }

    private static UserDataUsageRow[] CreateRows(UserDataUsageSnapshot usage)
    {
        return Enum.GetValues<UserDataCategory>()
            .OrderByDescending(category => usage.Bytes.GetValueOrDefault(category))
            .Select(category =>
            {
                var bytes = usage.Bytes.GetValueOrDefault(category);
                var percentage = usage.TotalBytes == 0 ? 0 : 100d * bytes / usage.TotalBytes;
                var key = category switch
                {
                    UserDataCategory.SPEECH_MODELS => "Settings.UserDataSpeechModels",
                    UserDataCategory.LIBRARY => "Settings.UserDataLibrary",
                    UserDataCategory.FONTS => "Settings.UserDataFonts",
                    UserDataCategory.CACHE => "Settings.UserDataCache",
                    UserDataCategory.AUTOMATION => "Settings.UserDataAutomation",
                    UserDataCategory.SETTINGS => "Settings.UserDataSettings",
                    UserDataCategory.LOGS_AND_BACKUPS => "Settings.UserDataLogsAndBackups",
                    UserDataCategory.OTHER => "Settings.UserDataOther",
                    _ => throw new ArgumentOutOfRangeException(nameof(category))
                };
                var share = percentage is > 0 and < 0.01 ? Localization.Format("Settings.UserDataSmallShare", 0.01)
                    : Localization.Format("Settings.UserDataShare", percentage);
                return new UserDataUsageRow(Localization.Get(key), bytes, FileSizeFormatter.Format(bytes), share, category);
            }).ToArray();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        disposed = true;
        CancelCurrent();
        scan = null;
        clear = null;
        LaunchDirectoryAsync = null;
    }
}
