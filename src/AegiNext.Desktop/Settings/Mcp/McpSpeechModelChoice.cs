using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.Mcp;

public sealed class McpSpeechModelChoice : ObservableObject
{
    internal McpSpeechModelChoice(McpSpeechModel model)
    {
        Model = model;
    }

    internal McpSpeechModel Model { get; }
    public string DisplayName => Model.DisplayName;

    public string SizeLabel => FormatSize(Model.ByteLength);

    internal static string FormatSize(long bytes)
    {
        return bytes switch
        {
            >= 1_000_000_000L => Localization.Format("Settings.McpSpeechSizeGb", bytes / 1_000_000_000d),
            >= 1_000_000L => Localization.Format("Settings.McpSpeechSizeMb", bytes / 1_000_000d),
            _ => Localization.Format("Settings.McpSpeechSizeKb", bytes / 1_000d)
        };
    }

    internal void RefreshLanguage() => OnPropertyChanged(nameof(SizeLabel));
}
