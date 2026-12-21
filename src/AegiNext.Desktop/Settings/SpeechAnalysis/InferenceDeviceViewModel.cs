using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Inference;
using AegiNext.Inference;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.SpeechAnalysis;

/// <summary>Owns the independent local choice, capability snapshot and serialized saves for an engine.</summary>
public sealed class InferenceDeviceViewModel : ObservableObject
{
    private readonly string directory;
    private readonly Func<IReadOnlyList<BackendCapability>> probe;
    private InferenceDeviceChoice selectedMode;
    private InferenceBackend? savedMode;
    private string? errorDetail;
    private int revision;
    internal Func<string, Task>? PresentSaveFailure { get; set; }
    internal Action? Saved { get; set; }
    internal InferenceEngine Engine { get; }

    internal InferenceDeviceViewModel(string directory, InferenceEngine engine, Func<IReadOnlyList<BackendCapability>> probe)
    {
        this.directory = directory;
        this.probe = probe;
        Engine = engine;
        try
        {
            savedMode = InferencePreferences.Read(directory, engine);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            errorDetail = exception.Message;
        }

        var accelerator = OperatingSystem.IsMacOS() ? InferenceBackend.CoreML : InferenceBackend.Npu;
        List<InferenceDeviceChoice> modes = [new(null), new(accelerator), new(InferenceBackend.Gpu), new(InferenceBackend.Cpu)];
        if (savedMode is { } previous && modes.All(choice => choice.Mode != previous))
        {
            modes.Add(new(previous));
        }
        Modes = modes;
        selectedMode = Modes.Single(choice => choice.Mode == savedMode);
        Refresh();
    }

    public string Header => Localization.Get(Engine switch
    {
        InferenceEngine.Koumori => "Settings.InferenceKoumori",
        InferenceEngine.Speaker => "Settings.InferenceSpeaker",
        _ => "Settings.McpSpeechComputeMode"
    });
    public IReadOnlyList<InferenceDeviceChoice> Modes { get; }
    public InferenceDeviceChoice SelectedMode
    {
        get => selectedMode;
        set
        {
            if (value is null || value == selectedMode)
            {
                return;
            }
            if (!value.IsEnabled || !Modes.Contains(value))
            {
                OnPropertyChanged();
                return;
            }
            selectedMode = value;
            if (save.IsCompleted)
            {
                save = SaveAsync();
            }
            errorDetail = null;
            OnPropertyChanged();
            RefreshError();
        }
    }

    public string? Error => errorDetail is not null ? Localization.Format("Settings.McpSpeechComputeModeFailed", errorDetail)
        : probing.IsCompleted || hasSnapshot ? selectedMode.Reason : null;
    public bool HasError => !string.IsNullOrEmpty(Error);
    private bool hasSnapshot;
    private Task probing = Task.CompletedTask;
    private Task save = Task.CompletedTask;
    internal Task Completion => Task.WhenAll(save, probing);

    internal void Refresh()
    {
        var previous = probing;
        probing = Task.WhenAll(previous, ProbeAsync(++revision));
    }

    private async Task ProbeAsync(int requested)
    {
        try
        {
            var capabilities = await Task.Run(probe);
            if (revision != requested)
            {
                return;
            }
            InferenceBackend? automatic = null;
            if (capabilities.Any(item => item.IsAvailable))
            {
                automatic = InferenceBackendSelector.Select(null, capabilities);
            }
            foreach (var mode in Modes)
            {
                mode.Update(capabilities.FirstOrDefault(item => item.Backend == mode.Mode), automatic);
            }
            hasSnapshot = true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InferenceBackendException
                                         or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            if (revision != requested)
            {
                return;
            }
            errorDetail = exception.Message;
        }
        RefreshError();
    }

    private async Task SaveAsync()
    {
        await Task.Yield();
        while (selectedMode.Mode != savedMode)
        {
            var choice = selectedMode;
            try
            {
                await InferencePreferences.SaveAsync(directory, Engine, choice.Mode, CancellationToken.None);
                savedMode = choice.Mode;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (selectedMode != choice)
                {
                    continue;
                }
                SetProperty(ref selectedMode, Modes.Single(mode => mode.Mode == savedMode), nameof(SelectedMode));
                if (PresentSaveFailure is { } present)
                {
                    await present(Localization.Format("Settings.McpSpeechComputeModeFailed", exception.Message));
                }
                else
                {
                    errorDetail = exception.Message;
                }
                RefreshError();
                continue;
            }
            Saved?.Invoke();
        }
    }

    private void RefreshError()
    {
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(HasError));
    }

    internal void RefreshLanguage()
    {
        foreach (var mode in Modes)
        {
            mode.RefreshLanguage();
        }
        OnPropertyChanged(nameof(Header));
        RefreshError();
    }
}
