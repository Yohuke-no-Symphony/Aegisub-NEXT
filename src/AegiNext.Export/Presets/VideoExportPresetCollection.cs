using System.Collections.Immutable;

namespace AegiNext.Export.Presets;

/// <summary>The root contract for the versioned rendered video export preset shared by the personal library and the preset of .aegiexports for exchanging files.</summary>
public sealed record VideoExportPresetCollection
{
    public const int CURRENT_VERSION = 3;

    public int Version { get; init; } = CURRENT_VERSION;
    public ImmutableArray<VideoExportPreset> Presets { get; init; } = [];
}
