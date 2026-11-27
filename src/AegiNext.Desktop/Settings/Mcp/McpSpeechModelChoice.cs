using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.Mcp;

public sealed class McpSpeechModelChoice : ObservableObject
{
    internal McpSpeechModelChoice(McpSpeechModel model, bool isInstalled)
    {
        Model = model;
        IsInstalled = isInstalled;
    }

    internal McpSpeechModel Model { get; }
    internal bool IsInstalled { get; }

    public string Label
    {
        get
        {
            var size = Model.ByteLength >= 1_000_000_000L
                ? Localization.Format("Settings.McpSpeechSizeGb", Model.ByteLength / 1_000_000_000d)
                : Localization.Format("Settings.McpSpeechSizeMb", Model.ByteLength / 1_000_000d);
            var label = $"{Model.DisplayName} · {size}";
            return IsInstalled ? Localization.Format("Settings.McpSpeechInstalledChoice", label) : label;
        }
    }

    internal void RefreshLanguage() => OnPropertyChanged(nameof(Label));
}
