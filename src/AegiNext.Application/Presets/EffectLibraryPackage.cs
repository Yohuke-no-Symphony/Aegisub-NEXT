using AegiNext.Core.Presets;
using System.Collections.Immutable;
using AegiNext.Core.Fonts;
using AegiNext.Application.Speakers;

namespace AegiNext.Application.Presets;

/// <summary>可共享的个人样式、特效与角色声库，不携带设置或存储修订。</summary>
public sealed record EffectLibraryPackage
{
    public SubtitleStylePresetCollection Styles { get; init; } = new();
    public EffectScriptPresetDocument Effects { get; init; } = new();
    public bool IncludesFonts { get; init; } = true;
    public ImmutableArray<FontFamilyBundle> FontFamilies { get; init; } = [];
    public ImmutableArray<SpeakerVoiceProfile> Voices { get; init; } = [];
}
