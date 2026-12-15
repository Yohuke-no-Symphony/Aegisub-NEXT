using System.Collections.Immutable;

namespace AegiNext.Application.Presets;

/// <summary>A versioned personal effect script library that is independent of the project files.</summary>
public sealed record EffectScriptPresetDocument
{
    public int Version { get; init; } = 1;
    public ImmutableArray<EffectScriptPreset> Presets { get; init; } = [];
}
