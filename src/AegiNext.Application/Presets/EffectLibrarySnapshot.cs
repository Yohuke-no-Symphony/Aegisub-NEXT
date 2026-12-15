using AegiNext.Core.Presets;
using System.Collections.Immutable;
using AegiNext.Core.Fonts;
using AegiNext.Application.Speakers;

namespace AegiNext.Application.Presets;

/// <summary>Snapshot of styles, effects, and character sound libraries in the same persistence commit; revisions are used to detect concurrent updates.</summary>
public sealed record EffectLibrarySnapshot
{
    public ImmutableArray<FontFamilyBundle> FontFamilies { get; init; } = [];
    public Guid Revision { get; init; }
    public SubtitleStylePresetCollection Styles { get; init; } = new();
    public EffectScriptPresetDocument Effects { get; init; } = new();
    public ImmutableArray<SpeakerVoiceProfile> Voices { get; init; } = [];
}
