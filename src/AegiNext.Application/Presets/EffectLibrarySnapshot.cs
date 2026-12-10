using AegiNext.Core.Presets;
using System.Collections.Immutable;
using AegiNext.Core.Fonts;
using AegiNext.Application.Speakers;

namespace AegiNext.Application.Presets;

/// <summary>同一次持久化提交中的样式、特效和角色声库快照；修订用于检测并发更新。</summary>
public sealed record EffectLibrarySnapshot
{
    public ImmutableArray<FontFamilyBundle> FontFamilies { get; init; } = [];
    public Guid Revision { get; init; }
    public SubtitleStylePresetCollection Styles { get; init; } = new();
    public EffectScriptPresetDocument Effects { get; init; } = new();
    public ImmutableArray<SpeakerVoiceProfile> Voices { get; init; } = [];
}
