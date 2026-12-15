using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Shortcuts;

namespace AegiNext.Desktop.Settings.Shortcuts;

/// <summary>The partition title in the single shortcut key list, or the command line. Only the command line is used for selection and editing purposes.</summary>
public sealed class ShortcutSettingsListItem
{
    /// <summary>Create a localization partition title that does not participate in the selection process.</summary>
    public ShortcutSettingsListItem(string sectionTitleKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionTitleKey);
        SectionTitleKey = sectionTitleKey;
    }

    /// <summary>Refer to the existing command draft without creating a second binding state.</summary>
    public ShortcutSettingsListItem(ShortcutSettingRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        Row = row;
    }

    public ShortcutSettingRow? Row { get; }
    public string? SectionTitleKey { get; }
    public string SectionTitle => SectionTitleKey is null ? string.Empty : Localization.Get(SectionTitleKey);
    public bool IsCommand => Row is not null;
}
