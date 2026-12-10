using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.SpeechAnalysis;

/// <summary>Represents a stable compute-mode choice with a localized label.</summary>
public sealed class WhisperComputeModeChoice : ObservableObject
{
    private readonly string labelKey;

    internal WhisperComputeModeChoice(McpSpeechComputeMode mode, string labelKey)
    {
        Mode = mode;
        this.labelKey = labelKey;
    }

    internal McpSpeechComputeMode Mode { get; }
    public string Label => Localization.Get(labelKey);
    internal void RefreshLanguage() => OnPropertyChanged(nameof(Label));
}
