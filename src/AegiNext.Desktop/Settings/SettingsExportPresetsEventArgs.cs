using System.Collections.Immutable;
using AegiNext.Export.Presets;

namespace AegiNext.Desktop.Settings;

/// <summary>The saved preset and immutable snapshot exported in batches do not include the edited draft.</summary>
public sealed class SettingsExportPresetsEventArgs(ImmutableArray<VideoExportPreset> presets) : EventArgs
{
    public ImmutableArray<VideoExportPreset> Presets { get; } = presets;
}
