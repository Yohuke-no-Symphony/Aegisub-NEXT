using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.Mcp;

public sealed class McpSpeechComputeModeChoice : ObservableObject
{
    private readonly string labelKey;

    internal McpSpeechComputeModeChoice(McpSpeechComputeMode mode, string labelKey)
    {
        Mode = mode;
        this.labelKey = labelKey;
    }

    internal McpSpeechComputeMode Mode { get; }
    public string Label => Localization.Get(labelKey);

    internal void RefreshLanguage() => OnPropertyChanged(nameof(Label));
}
