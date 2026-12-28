using AegiNext.Core.Presets;
using System.Collections.Immutable;
using AegiNext.Core.Fonts;
using AegiNext.Application.EffectDesigns;
using AegiNext.Application.Speakers;
using AegiNext.Export.Presets;

namespace AegiNext.Application.Presets;

/// <summary>Ordered resources published together at one revision for concurrent update detection.</summary>
public sealed record EffectLibrarySnapshot
{
    public ImmutableArray<FontFamilyBundle> FontFamilies { get; init; } = [];
    public Guid Revision { get; init; }
    public SubtitleStylePresetCollection Styles { get; init; } = new();
    public EffectScriptPresetDocument Effects { get; init; } = new();
    public ImmutableArray<EffectBlock> Blocks { get; init; } = [];
    public ImmutableArray<SpeakerVoiceProfile> Voices { get; init; } = [];
    public VideoExportPresetCollection ExportPresets { get; init; } = new();
}
