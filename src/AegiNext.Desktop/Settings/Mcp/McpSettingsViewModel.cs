using System.Globalization;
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
    private McpDesktopAutomation? automation;
    private McpHarnessRegistration? registrations;
    private IReadOnlyList<McpHarnessInstallation> installations = [];
    private McpServiceStatus? status;
    private string portText = McpPreferences.DEFAULT_PORT.ToString(CultureInfo.InvariantCulture);
    private string timingRequirements = string.Empty;
    private string? error;
    private string? feedbackKey;
    private bool busy;
    private bool refreshing;
    private bool disposed;

    public McpSettingsViewModel()
    {
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => CanSave);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy);
        RegisterCommand = new AsyncRelayCommand<McpHarnessRow>(RegisterAsync, row => !IsBusy && status?.Listening == true && row?.CanRegister == true);
        RevokeCommand = new AsyncRelayCommand<McpHarnessRow>(RevokeAsync, row => !IsBusy && status is not null && row?.CanRevoke == true);
        timer.Tick += OnTick;
    }

    public IAsyncRelayCommand SaveCommand { get; }
    public IAsyncRelayCommand RefreshCommand { get; }
    public IAsyncRelayCommand<McpHarnessRow> RegisterCommand { get; }
    public IAsyncRelayCommand<McpHarnessRow> RevokeCommand { get; }
    public IReadOnlyList<McpHarnessRow> Clients { get; private set; } = [];
    public McpSpeechModelSettingsViewModel? SpeechModel { get; private set; }
    public string ServiceState => Localization.Get(status?.Listening == true ? "Settings.McpListening" : "Settings.McpUnavailable");
    public string Endpoint => status?.Preferences.Endpoint ?? string.Empty;
    public string? ServiceError => status?.Error;
    public string? Error { get => error; private set => SetProperty(ref error, value); }
    public string? Feedback => feedbackKey is null ? null : Localization.Get(feedbackKey);
    public bool IsBusy
    {
        get => busy;
        private set
        {
            if (SetProperty(ref busy, value))
            {
                RefreshCommands();
            }
        }
    }

    public bool CanSave => !IsBusy && status is not null &&
        (PortText != status.Preferences.Port.ToString(CultureInfo.InvariantCulture) || TimingRequirements != status.Preferences.TimingRequirements);

    public string PortText
    {
        get => portText;
        set
        {
            if (SetProperty(ref portText, value))
            {
                RefreshCommands();
            }
        }
    }

    public string TimingRequirements
    {
        get => timingRequirements;
        set
        {
            if (SetProperty(ref timingRequirements, value))
            {
                RefreshCommands();
            }
        }
    }

    internal void Attach(McpDesktopAutomation? service, string preferencesDirectory)
    {
        automation = service;
        SpeechModel = new(preferencesDirectory);
        OnPropertyChanged(nameof(SpeechModel));
        if (service is not null)
        {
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

    private async Task RefreshAsync()
    {
        try
        {
            installations = await Task.Run(McpHarnessDiscovery.Read, lifetime.Token);
            if (!disposed)
            {
                await RefreshStatusAsync();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OperationCanceledException or ArgumentException)
        {
            if (!disposed)
            {
                Error = Localization.Format("Settings.McpFailed", exception.Message);
            }
        }
    }

    private async Task RefreshStatusAsync()
    {
        if (refreshing || disposed)
        {
            return;
        }
        refreshing = true;
        var service = automation;
        try
        {
            var updated = service is null ? null : await service.GetStatusAsync(lifetime.Token);
            if (!disposed && !IsBusy)
            {
                AcceptStatus(updated);
            }
        }
        catch (Exception exception) when (exception is IOException or McpOperationException or OperationCanceledException or ObjectDisposedException)
        {
            if (!disposed && !IsBusy)
            {
                AcceptStatus(null);
            }
        }
        finally
        {
            refreshing = false;
        }
    }

    private Task SaveAsync() => RunAsync(async token =>
    {
        if (!int.TryParse(PortText, NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
        {
            Error = Localization.Get("Settings.McpInvalidPort");
            return;
        }
        var next = new McpPreferences(port, TimingRequirements);
        next.Validate();
        AcceptStatus(await automation!.SaveSettingsAsync(new(status!.Preferences, next), token), resetDraft: true);
        ShowFeedback("Settings.McpSaved");
    });

    private Task RegisterAsync(McpHarnessRow? row) => RunAsync(async token =>
    {
        if (row is not null && registrations is not null && status?.Listening == true)
        {
            AcceptStatus(await registrations.RegisterAsync(row.Installation, status.Preferences, token));
            ShowFeedback("Settings.McpRegistrationSaved");
        }
    });

    private Task RevokeAsync(McpHarnessRow? row) => RunAsync(async token =>
    {
        if (row is not null && registrations is not null)
        {
            AcceptStatus(await registrations.RevokeAsync(row.Installation, token));
            ShowFeedback("Settings.McpRegistrationRemoved");
        }
    });

    private async Task RunAsync(Func<CancellationToken, Task> operation)
    {
        if (disposed || IsBusy || automation is null)
        {
            return;
        }
        IsBusy = true;
        Error = null;
        ShowFeedback(null);
        try
        {
            await operation(lifetime.Token);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or
                                          ArgumentException or McpOperationException or OperationCanceledException or InvalidOperationException)
        {
            if (!disposed)
            {
                Error = Localization.Format("Settings.McpFailed", exception.Message);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void AcceptStatus(McpServiceStatus? next, bool resetDraft = false)
    {
        if (disposed)
        {
            return;
        }
        var previous = status?.Preferences;
        status = next;
        if (next is not null)
        {
            if (resetDraft || portText == (previous?.Port ?? McpPreferences.DEFAULT_PORT).ToString(CultureInfo.InvariantCulture))
            {
                PortText = next.Preferences.Port.ToString(CultureInfo.InvariantCulture);
            }
            if (resetDraft || timingRequirements == (previous?.TimingRequirements ?? string.Empty))
            {
                TimingRequirements = next.Preferences.TimingRequirements;
            }
        }
        RefreshClientText();
        OnPropertyChanged(nameof(Endpoint));
        OnPropertyChanged(nameof(ServiceError));
    }

    internal void RefreshLanguage()
    {
        SpeechModel?.RefreshLanguage();
        RefreshClientText();
    }

    private void RefreshClientText()
    {
        Clients = installations.Select(installation => new McpHarnessRow(installation,
            status?.Clients.FirstOrDefault(entry => entry.ClientId == installation.Id), status?.Preferences.Port ?? McpPreferences.DEFAULT_PORT,
            RegisterCommand, RevokeCommand)).ToArray();
        OnPropertyChanged(nameof(Clients));
        OnPropertyChanged(nameof(ServiceState));
        OnPropertyChanged(nameof(Feedback));
        RefreshCommands();
    }

    private void ShowFeedback(string? key)
    {
        feedbackKey = key;
        OnPropertyChanged(nameof(Feedback));
    }

    private void RefreshCommands()
    {
        OnPropertyChanged(nameof(CanSave));
        SaveCommand.NotifyCanExecuteChanged();
        RefreshCommand.NotifyCanExecuteChanged();
        RegisterCommand.NotifyCanExecuteChanged();
        RevokeCommand.NotifyCanExecuteChanged();
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        timer.Stop();
        timer.Tick -= OnTick;
        SpeechModel?.Dispose();
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
