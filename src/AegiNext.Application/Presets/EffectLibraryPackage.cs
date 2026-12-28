using AegiNext.Core.Presets;
using System.Collections.Immutable;
using AegiNext.Core.Fonts;
using AegiNext.Application.EffectDesigns;
using AegiNext.Application.Speakers;
using AegiNext.Export.Presets;

namespace AegiNext.Application.Presets;

/// <summary>Portable personal resources without application preferences or repository revisions.</summary>
public sealed record EffectLibraryPackage
{
    public SubtitleStylePresetCollection Styles { get; init; } = new();
    public EffectScriptPresetDocument Effects { get; init; } = new();
    public ImmutableArray<EffectBlock> Blocks { get; init; } = [];
    public bool IncludesFonts { get; init; } = true;
    public ImmutableArray<FontFamilyBundle> FontFamilies { get; init; } = [];
    public ImmutableArray<SpeakerVoiceProfile> Voices { get; init; } = [];
    public VideoExportPresetCollection ExportPresets { get; init; } = new();
}
