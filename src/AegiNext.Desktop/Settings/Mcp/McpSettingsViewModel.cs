using System.Globalization;
using System.Text;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using AegiNext.Mcp.Protocol;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Settings.Mcp;

public sealed class McpSettingsViewModel : ObservableObject, IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private McpHarnessRegistration? registrations;
    private IReadOnlyList<McpHarnessInstallation> installations = [];
    private McpServiceStatus? status;
    private McpPreferences savedPreferences = new();
    private Task currentOperation = Task.CompletedTask;
    private Task currentSave = Task.CompletedTask;
    private string portText = McpPreferences.DEFAULT_PORT.ToString(CultureInfo.InvariantCulture);
    private string timingRequirements = string.Empty;
    private (string Key, string Detail)? operationError;
    private string? feedbackKey;
    private int? pendingPort;
    private int operationRevision;
    private int harnessScanRevision;
    private bool supportEnabled;
    private bool timingSavePending;
    private bool validatePort;
    private bool busy;
    private bool refreshing;
    private bool disposed;
    private bool showUndetectedClients;

    public McpSettingsViewModel()
    {
        supportEnabled = savedPreferences.Enabled;
        CopyEndpointCommand = new AsyncRelayCommand(CopyEndpointAsync, () => !string.IsNullOrEmpty(Endpoint));
        RefreshCommand = new AsyncRelayCommand(() => RefreshAsync(interactive: true), () => !IsBusy);
        RegisterCommand = new AsyncRelayCommand<McpHarnessRow>(RegisterAsync, row => !IsBusy && status?.Listening == true && row?.CanRegister == true);
        RevokeCommand = new AsyncRelayCommand<McpHarnessRow>(RevokeAsync, row => !IsBusy && status is not null && row?.CanRevoke == true);
        InstallSkillCommand = new AsyncRelayCommand<McpHarnessRow>(InstallSkillAsync,
            row => !IsBusy && row?.CanInstallSkill == true);
        timer.Tick += OnTick;
        saveTimer.Tick += OnSaveTick;
    }

    internal Func<IReadOnlyList<McpHarnessInstallation>> ReadInstallations { get; set; } = McpHarnessDiscovery.Read;
    internal Func<CancellationToken, Task<McpServiceStatus>>? ReadStatusAsync { get; set; }
    internal Func<McpPreferencesChange, CancellationToken, Task<McpServiceStatus>>? SavePreferencesAsync { get; set; }
    internal Func<string, CancellationToken, Task<bool>>? ConfirmSkillReplacementAsync { get; set; }
    internal Func<string, CancellationToken, Task>? PresentOperationError { get; set; }
    internal Func<string, Task>? WriteClipboardAsync { get; set; }
    public IAsyncRelayCommand CopyEndpointCommand { get; }
    public IAsyncRelayCommand RefreshCommand { get; }
    public IAsyncRelayCommand<McpHarnessRow> RegisterCommand { get; }
    public IAsyncRelayCommand<McpHarnessRow> RevokeCommand { get; }
    public IAsyncRelayCommand<McpHarnessRow> InstallSkillCommand { get; }
    public IReadOnlyList<McpHarnessRow> Clients { get; private set; } = [];
    public bool HasUndetectedClients => Clients.Any(row => !row.CanRegister && !row.CanRevoke);
    public IReadOnlyList<McpHarnessRow> VisibleClients => ShowUndetectedClients ? Clients :
        Clients.Where(row => row.CanRegister || row.CanRevoke).ToArray();
    public bool ShowUndetectedClients
    {
        get => showUndetectedClients;
        set
        {
            if (SetProperty(ref showUndetectedClients, value))
            {
                OnPropertyChanged(nameof(VisibleClients));
            }
        }
    }

    public bool IsListening => status?.Listening == true;

    public string ServiceState => Localization.Get(status switch
    {
        { Preferences.Enabled: false } => "Settings.McpDisabled",
        { Listening: true } => "Settings.McpListening",
        _ => "Settings.McpUnavailable"
    });
    public string Endpoint => status?.Preferences.Endpoint ?? string.Empty;
    public string? ServiceError => status?.Error;
    public string? Error => operationError is { } error ? Localization.Format(error.Key, error.Detail) : (validatePort && !TryReadPort(out _)
        ? Localization.Get("Settings.McpInvalidPort")
        : TimingRequirementsTooLong ? Localization.Format("Settings.McpTimingTooLong", McpPreferences.MAXIMUM_TIMING_REQUIREMENTS_BYTES) : null);
    public string? Feedback => feedbackKey is null ? null : Localization.Get(feedbackKey);
    public bool IsBusy
    {
        get => busy;
        private set
        {
            if (SetProperty(ref busy, value))
            {
                OnPropertyChanged(nameof(CanChangeSupport));
                RefreshCommands();
            }
        }
    }

    public bool CanChangeSupport => !IsBusy && status is not null && SavePreferencesAsync is not null;

    public bool SupportEnabled
    {
        get => supportEnabled;
        set
        {
            if (CanChangeSupport && SetProperty(ref supportEnabled, value))
            {
                _ = SavePendingSettingsAsync();
            }
        }
    }

    public string PortText
    {
        get => portText;
        set
        {
            if (SetProperty(ref portText, value ?? string.Empty))
            {
                pendingPort = null;
                validatePort = false;
                OnPropertyChanged(nameof(Error));
            }
        }
    }

    public string TimingRequirements
    {
        get => timingRequirements;
        set
        {
            if (SetProperty(ref timingRequirements, value ?? string.Empty))
            {
                timingSavePending = true;
                saveTimer.Stop();
                ScheduleSave();
                OnPropertyChanged(nameof(Error));
            }
        }
    }

    private bool HasPendingSave => timingSavePending || pendingPort is not null || SupportEnabled != savedPreferences.Enabled;
    private bool TimingRequirementsTooLong => Encoding.UTF8.GetByteCount(TimingRequirements) > McpPreferences.MAXIMUM_TIMING_REQUIREMENTS_BYTES;

    internal void Attach(McpDesktopAutomation? service, string preferencesDirectory)
    {
        if (service is not null)
        {
            ReadStatusAsync = service.GetStatusAsync;
            SavePreferencesAsync = service.SaveSettingsAsync;
            registrations = new(service, new McpProfile(preferencesDirectory));
        }
    }

    internal void SetActive(bool active)
    {
        if (active && !disposed)
        {
            _ = RefreshAsync();
            timer.Start();
        }
        else
        {
            timer.Stop();
        }
    }

    private async void OnTick(object? sender, EventArgs args)
    {
        if (!IsBusy)
        {
            await RefreshStatusAsync();
        }
    }

    private async void OnSaveTick(object? sender, EventArgs args) => await SavePendingSettingsAsync();

    internal Task CommitPortAsync()
    {
        if (disposed)
        {
            return Task.CompletedTask;
        }

        QueuePort();
        return SavePendingSettingsAsync();
    }

    internal async Task FlushPendingSettingsAsync()
    {
        if (disposed)
        {
            return;
        }

        if (status is not null && SavePreferencesAsync is not null)
        {
            QueuePort();
        }
        await currentSave;
        while (!disposed && HasPendingSave && status is not null && SavePreferencesAsync is not null)
        {
            await currentOperation;
            await SavePendingSettingsAsync();
        }
    }

    private async Task RefreshAsync(bool interactive = false)
    {
        if (disposed || IsBusy)
        {
            return;
        }

        var revision = operationRevision;
        var scan = ++harnessScanRevision;
        try
        {
            var detected = await Task.Run(ReadInstallationsWithSkillStates, lifetime.Token);
            if (!disposed && revision == operationRevision && scan == harnessScanRevision)
            {
                installations = detected;
                RefreshClientText();
                await RefreshStatusAsync();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (!disposed && revision == operationRevision && scan == harnessScanRevision)
            {
                if (interactive)
                {
                    await PresentFailureAsync("Settings.McpFailed", exception.Message);
                }
                else
                {
                    ShowOperationError(("Settings.McpFailed", exception.Message));
                }
            }
        }
    }

    private IReadOnlyList<McpHarnessInstallation> ReadInstallationsWithSkillStates()
    {
        var detected = ReadInstallations();
        var skillStates = detected.Select(installation => installation.SkillDirectory).Distinct()
            .ToDictionary(directory => directory, McpHarnessSkillInstaller.ReadState);
        return detected.Select(installation => installation with { SkillState = skillStates[installation.SkillDirectory] }).ToArray();
    }

    private async Task RefreshStatusAsync()
    {
        if (refreshing || disposed)
        {
            return;
        }
        refreshing = true;
        var revision = operationRevision;
        var read = ReadStatusAsync;
        try
        {
            var updated = read is null ? null : await read(lifetime.Token);
            if (!disposed && !IsBusy && revision == operationRevision)
            {
                AcceptStatus(updated);
            }
        }
        catch (Exception exception) when (exception is IOException or McpOperationException or OperationCanceledException or ObjectDisposedException)
        {
            if (!disposed && !IsBusy && revision == operationRevision)
            {
                AcceptStatus(null);
            }
        }
        finally
        {
            refreshing = false;
        }
    }

    private void QueuePort()
    {
        validatePort = true;
        pendingPort = TryReadPort(out var port) ? port : null;
        OnPropertyChanged(nameof(Error));
    }

    private bool TryReadPort(out int port) =>
        int.TryParse(PortText, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1 and <= 65535;

    private void ScheduleSave()
    {
        if (!disposed && !IsBusy && status is not null && SavePreferencesAsync is not null && HasPendingSave && !saveTimer.IsEnabled)
        {
            saveTimer.Start();
        }
    }

    private Task SavePendingSettingsAsync()
    {
        saveTimer.Stop();
        if (disposed || IsBusy || status is null || SavePreferencesAsync is not { } save || !HasPendingSave)
        {
            return Task.CompletedTask;
        }

        var expected = savedPreferences;
        var port = pendingPort;
        var submittedPort = port is null ? null : PortText;
        var timing = timingSavePending && !TimingRequirementsTooLong ? TimingRequirements : null;
        var next = expected with
        {
            Port = port ?? expected.Port,
            TimingRequirements = timing ?? expected.TimingRequirements,
            Enabled = SupportEnabled
        };
        pendingPort = null;
        timingSavePending = false;
        if (next == expected)
        {
            NormalizePort(submittedPort, expected.Port);
            return Task.CompletedTask;
        }

        currentSave = RunAsync(async token =>
        {
            try
            {
                var updated = await save(new(expected, next), token);
                AcceptStatus(updated, synchronizeDrafts: false);
                NormalizePort(submittedPort, updated.Preferences.Port);
            }
            catch (Exception exception) when (exception is IOException or McpOperationException { Code: "service_unavailable" })
            {
                if (!disposed)
                {
                    if (submittedPort is not null && PortText == submittedPort)
                    {
                        pendingPort ??= port;
                    }
                    timingSavePending |= timing is not null && TimingRequirements == timing;
                    AcceptStatus(null);
                }
                throw;
            }
            finally
            {
                if (!disposed)
                {
                    SetProperty(ref supportEnabled, savedPreferences.Enabled, nameof(SupportEnabled));
                }
            }
        });
        return currentSave;
    }

    private void NormalizePort(string? submittedPort, int port)
    {
        if (!disposed && submittedPort is not null && PortText == submittedPort)
        {
            SetProperty(ref portText, port.ToString(CultureInfo.InvariantCulture), nameof(PortText));
        }
    }

    private async Task CopyEndpointAsync()
    {
        if (disposed || string.IsNullOrEmpty(Endpoint) || WriteClipboardAsync is not { } write)
        {
            return;
        }

        try
        {
            await write(Endpoint);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException or
                                          NotSupportedException or System.Runtime.InteropServices.ExternalException)
        {
            if (!disposed)
            {
                await PresentFailureAsync("Settings.McpFailed", exception.Message);
            }
        }
    }

    private Task RegisterAsync(McpHarnessRow? row) => RunAsync(async token =>
    {
        if (row is not null && registrations is not null && status?.Listening == true)
        {
            ShowFeedback(null);
            AcceptStatus(await registrations.RegisterAsync(row.Installation, status.Preferences, token));
            ShowFeedback("Settings.McpRegistrationSaved");
        }
    });

    private Task RevokeAsync(McpHarnessRow? row) => RunAsync(async token =>
    {
        if (row is not null && registrations is not null)
        {
            ShowFeedback(null);
            AcceptStatus(await registrations.RevokeAsync(row.Installation, token));
            ShowFeedback("Settings.McpRegistrationRemoved");
        }
    });

    private Task InstallSkillAsync(McpHarnessRow? row) => RunAsync(async token =>
    {
        if (row is not { CanInstallSkill: true })
        {
            return;
        }

        var directory = row.Installation.SkillDirectory;
        ShowFeedback(null);
        var result = await McpHarnessSkillInstaller.InstallAsync(directory, ConfirmSkillReplacementAsync, token);
        if (!disposed && result != McpHarnessSkillInstallResult.CANCELLED)
        {
            installations = installations.Select(installation => installation.SkillDirectory == directory
                ? installation with { SkillState = McpHarnessSkillState.INSTALLED }
                : installation).ToArray();
            RefreshClientText();
            ShowFeedback(result == McpHarnessSkillInstallResult.INSTALLED ? "Settings.McpSkillInstalled" : "Settings.McpSkillAlreadyInstalled");
        }
    });

    private Task RunAsync(Func<CancellationToken, Task> operation)
    {
        if (disposed || IsBusy)
        {
            return Task.CompletedTask;
        }
        currentOperation = RunCoreAsync(operation);
        return currentOperation;
    }

    private async Task RunCoreAsync(Func<CancellationToken, Task> operation)
    {
        operationRevision++;
        IsBusy = true;
        ShowOperationError(null);
        try
        {
            await operation(lifetime.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or
                                          ArgumentException or McpOperationException or InvalidOperationException)
        {
            if (!disposed)
            {
                var key = exception switch
                {
                    McpOperationException { Code: McpHarnessSkillInstaller.PATH_CONFLICT } => "Settings.McpSkillPathConflict",
                    McpOperationException { Code: McpHarnessSkillInstaller.TARGET_CHANGED } => "Settings.McpSkillTargetChanged",
                    McpOperationException { Code: McpHarnessSkillInstaller.RESOURCE_MISSING } => "Settings.McpSkillResourceMissing",
                    _ => "Settings.McpFailed"
                };
                await PresentFailureAsync(key, exception.Message);
            }
        }
        finally
        {
            IsBusy = false;
            ScheduleSave();
        }
    }

    private void AcceptStatus(McpServiceStatus? next, bool synchronizeDrafts = true)
    {
        if (disposed)
        {
            return;
        }
        var previous = savedPreferences;
        var registrationsChanged = status?.Preferences.Port != next?.Preferences.Port ||
                                   !(status?.Clients ?? []).SequenceEqual(next?.Clients ?? []);
        status = next;
        if (next is not null)
        {
            savedPreferences = next.Preferences;
            SetProperty(ref supportEnabled, savedPreferences.Enabled, nameof(SupportEnabled));
            if (synchronizeDrafts && pendingPort is null && portText == previous.Port.ToString(CultureInfo.InvariantCulture))
            {
                SetProperty(ref portText, savedPreferences.Port.ToString(CultureInfo.InvariantCulture), nameof(PortText));
            }
            if (synchronizeDrafts && !timingSavePending && timingRequirements == previous.TimingRequirements)
            {
                SetProperty(ref timingRequirements, savedPreferences.TimingRequirements, nameof(TimingRequirements));
            }
        }
        if (registrationsChanged)
        {
            RefreshClientText();
        }
        else
        {
            OnPropertyChanged(nameof(ServiceState));
            RefreshCommands();
        }
        CopyEndpointCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanChangeSupport));
        OnPropertyChanged(nameof(IsListening));
        OnPropertyChanged(nameof(Endpoint));
        OnPropertyChanged(nameof(ServiceError));
        ScheduleSave();
    }

    internal void RefreshLanguage()
    {
        RefreshClientText();
        OnPropertyChanged(nameof(Error));
    }

    private void RefreshClientText()
    {
        Clients = installations.Select(installation => new McpHarnessRow(installation,
            status?.Clients.FirstOrDefault(entry => entry.ClientId == installation.Id), status?.Preferences.Port ?? McpPreferences.DEFAULT_PORT,
            RegisterCommand, RevokeCommand, InstallSkillCommand)).ToArray();
        OnPropertyChanged(nameof(Clients));
        OnPropertyChanged(nameof(HasUndetectedClients));
        OnPropertyChanged(nameof(VisibleClients));
        OnPropertyChanged(nameof(ServiceState));
        OnPropertyChanged(nameof(Feedback));
        RefreshCommands();
    }

    private void ShowFeedback(string? key)
    {
        feedbackKey = key;
        OnPropertyChanged(nameof(Feedback));
    }

    private void ShowOperationError((string Key, string Detail)? error) => SetProperty(ref operationError, error, nameof(Error));

    private Task PresentFailureAsync(string key, string detail)
    {
        if (PresentOperationError is { } present)
        {
            return present(Localization.Format(key, detail), lifetime.Token);
        }
        ShowOperationError((key, detail));
        return Task.CompletedTask;
    }

    private void RefreshCommands()
    {
        RefreshCommand.NotifyCanExecuteChanged();
        RegisterCommand.NotifyCanExecuteChanged();
        RevokeCommand.NotifyCanExecuteChanged();
        InstallSkillCommand.NotifyCanExecuteChanged();
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        WriteClipboardAsync = null;
        timer.Stop();
        timer.Tick -= OnTick;
        saveTimer.Stop();
        saveTimer.Tick -= OnSaveTick;
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
