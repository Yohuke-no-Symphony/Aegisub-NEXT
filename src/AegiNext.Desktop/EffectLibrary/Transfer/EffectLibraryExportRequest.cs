using System.Collections.Immutable;
using AegiNext.Application.EffectDesigns;
using AegiNext.Application.Presets;
using AegiNext.Application.Speakers;
using AegiNext.Core.Presets;
using AegiNext.Export.Presets;

namespace AegiNext.Desktop.EffectLibrary.Transfer;

/// <summary>Freeze the materials and formats that are currently being exported.</summary>
internal sealed record EffectLibraryExportRequest(ImmutableArray<SubtitleStylePreset> Styles,
    ImmutableArray<EffectScriptPreset> Effects, EffectLibraryExportFormat Format, bool IncludeFonts = true)
{
    internal ImmutableArray<SpeakerVoiceProfile> Voices { get; init; } = [];
    internal ImmutableArray<VideoExportPreset> ExportPresets { get; init; } = [];
    internal ImmutableArray<EffectBlock> Blocks { get; init; } = [];
    internal int Count => Styles.Length + Effects.Length + Voices.Length + ExportPresets.Length + Blocks.Length;
}
