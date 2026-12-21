using AegiNext.Application.Speakers;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.Speech;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Inference;
using AegiNext.Koumori;
using AegiNext.Desktop.Settings.Koumori;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.SpeechAnalysis;

/// <summary>Owns the timing settings and local models independently of the MCP service.</summary>
public sealed class SpeechAnalysisSettingsViewModel : ObservableObject, IDisposable
{
    internal SpeechAnalysisSettingsViewModel(WorkbenchPreferences preferences)
    {
        Koumori = new(preferences);
    }

    public KoumoriSettingsViewModel Koumori { get; }
    public SpeechModelManagerViewModel? Models { get; private set; }
    public bool HasModelManagement => Models is not null;
    public InferenceDeviceViewModel? WhisperCompute { get; private set; }
    public InferenceDeviceViewModel? SpeakerCompute { get; private set; }
    internal IEnumerable<InferenceDeviceViewModel> Devices =>
        new[] { WhisperCompute, SpeakerCompute, Koumori.Compute }.OfType<InferenceDeviceViewModel>();
    internal Task Completion => Task.WhenAll(Devices.Select(device => device.Completion).Append(Models?.Completion ?? Task.CompletedTask));

    internal void Attach(string preferencesDirectory, Func<IReadOnlyList<SpeakerVoiceProfile>>? voices = null,
        Action? embeddingChanged = null, Func<InferenceEngine, IReadOnlyList<BackendCapability>>? probe = null)
    {
        var whisper = new McpSpeechModelStore(preferencesDirectory);
        var speakers = new SpeakerModelStore(preferencesDirectory);
        IReadOnlyList<BackendCapability> Capabilities(InferenceEngine engine) =>
            probe?.Invoke(engine) ?? engine switch
            {
                InferenceEngine.Koumori => KoumoriBackendProbe.GetCapabilities(Koumori.ResolvedModelDirectory),
                InferenceEngine.Whisper => McpWhisperRuntime.GetCapabilities(whisper),
                InferenceEngine.Speaker => SpeakerBackendProbe.GetCapabilities(speakers),
                _ => throw new ArgumentOutOfRangeException(nameof(engine))
            };

        WhisperCompute = new(preferencesDirectory, InferenceEngine.Whisper, () => Capabilities(InferenceEngine.Whisper));
        SpeakerCompute = new(preferencesDirectory, InferenceEngine.Speaker, () => Capabilities(InferenceEngine.Speaker));
        Koumori.Compute = new(preferencesDirectory, InferenceEngine.Koumori, () => Capabilities(InferenceEngine.Koumori));
        OnPropertyChanged(nameof(SpeakerCompute));
        Models = new(whisper, speakers, voices, embeddingChanged);
        OnPropertyChanged(nameof(WhisperCompute));
        OnPropertyChanged(nameof(Models));
        OnPropertyChanged(nameof(HasModelManagement));
    }

    internal void RefreshModelDevices()
    {
        WhisperCompute?.Refresh();
        SpeakerCompute?.Refresh();
    }

    internal Task CancelOperations()
    {
        Models?.Cancel();
        return Completion;
    }

    internal void RefreshLanguage()
    {
        Koumori.RefreshLanguage();
        Models?.RefreshLanguage();
        foreach (var device in Devices)
        {
            device.RefreshLanguage();
        }
    }

    /// <inheritdoc />
    public void Dispose() => Models?.Dispose();
}
