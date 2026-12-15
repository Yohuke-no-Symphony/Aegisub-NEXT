using System.Collections.Immutable;
using AegiNext.Application.Presets;
using AegiNext.Application.Speakers;
using AegiNext.Core.Presets;

namespace AegiNext.Desktop.EffectLibrary.Transfer;

/// <summary>Freeze the materials and formats that are currently being exported.</summary>
internal sealed record EffectLibraryExportRequest(ImmutableArray<SubtitleStylePreset> Styles,
    ImmutableArray<EffectScriptPreset> Effects, EffectLibraryExportFormat Format, bool IncludeFonts = true)
{
    internal ImmutableArray<SpeakerVoiceProfile> Voices { get; init; } = [];
}
