using AegiNext.Application.ColorTags;
using AegiNext.Desktop.Layouts;
using AegiNext.Export.Presets;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Settings.Transfer;

internal sealed record UserSettingsBundle
{
    public int SourceVersion { get; init; } = UserSettingsBundleStore.CURRENT_VERSION;
    public WorkbenchPreferences Preferences { get; init; } = new();
    public VideoExportPresetCollection ExportPresets { get; init; } = new();
    /// <summary>Complete personal tag library; v3 packages with outdated or omitted tags will be set to null. When restored, local files will remain in their original state or remain missing.</summary>
    public SubtitleColorTagLibraryDocument? ColorTags { get; init; } = new();
    public WorkspaceLayoutFile Layouts { get; init; } = new();
    public McpPreferences? Mcp { get; init; }
}
