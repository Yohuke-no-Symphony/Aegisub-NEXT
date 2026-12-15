using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace AegiNext.Core.Presets;

/// <summary>Versioned subtitle style library metadata that is independent of ProjectDocument.</summary>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "A collection of versioned swap files. The name is consistent with the established public API.")]
public sealed record SubtitleStylePresetCollection
{
    [SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "The project requires the use of ALL_UPPER as the constant value.")]
    public const int CURRENT_VERSION = 8;
    public int Version { get; init; } = CURRENT_VERSION;
    public ImmutableArray<SubtitleStylePreset> Presets { get; init; } = [];
}
