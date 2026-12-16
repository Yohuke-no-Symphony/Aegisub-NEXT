using AegiNext.Application.Speakers;
using AegiNext.Desktop.Automation;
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
    public WhisperComputeSettingsViewModel? WhisperCompute { get; private set; }
    internal Task Completion => Task.WhenAll(WhisperCompute?.Completion ?? Task.CompletedTask, Models?.Completion ?? Task.CompletedTask);

    internal void Attach(string preferencesDirectory, Func<IReadOnlyList<SpeakerVoiceProfile>>? voices = null,
        Action? embeddingChanged = null)
    {
        var whisper = new McpSpeechModelStore(preferencesDirectory);
        WhisperCompute = new(whisper);
        Models = new(whisper, new(preferencesDirectory), voices, embeddingChanged);
        OnPropertyChanged(nameof(WhisperCompute));
        OnPropertyChanged(nameof(Models));
        OnPropertyChanged(nameof(HasModelManagement));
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
        WhisperCompute?.RefreshLanguage();
    }

    /// <inheritdoc />
    public void Dispose() => Models?.Dispose();
}
