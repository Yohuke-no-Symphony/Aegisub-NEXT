using AegiNext.Core.Presets;
using System.Collections.Immutable;
using AegiNext.Core.Fonts;
using AegiNext.Application.Speakers;

namespace AegiNext.Application.Presets;

/// <summary>Shared personal styles, effects, and character sound libraries are not carried with any settings or stored revisions.</summary>
public sealed record EffectLibraryPackage
{
    public SubtitleStylePresetCollection Styles { get; init; } = new();
    public EffectScriptPresetDocument Effects { get; init; } = new();
    public bool IncludesFonts { get; init; } = true;
    public ImmutableArray<FontFamilyBundle> FontFamilies { get; init; } = [];
    public ImmutableArray<SpeakerVoiceProfile> Voices { get; init; } = [];
}
