using AegiNext.Desktop.I18n;

namespace AegiNext.Desktop.Settings;

internal static class FileSizeFormatter
{
    internal static string Format(long bytes) => bytes switch
    {
        >= 1_000_000_000_000L => Localization.Format("Settings.SizeTb", bytes / 1_000_000_000_000d),
        >= 1_000_000_000L => Localization.Format("Settings.McpSpeechSizeGb", bytes / 1_000_000_000d),
        >= 1_000_000L => Localization.Format("Settings.McpSpeechSizeMb", bytes / 1_000_000d),
        >= 1_000L => Localization.Format("Settings.McpSpeechSizeKb", bytes / 1_000d),
        _ => Localization.Format("Settings.SizeBytes", bytes)
    };
}
