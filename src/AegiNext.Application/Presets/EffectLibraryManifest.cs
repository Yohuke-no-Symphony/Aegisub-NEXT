using System.Collections.Immutable;
using System.Text.Json.Serialization;
using AegiNext.Application.Fonts;
using AegiNext.Application.Speakers;

namespace AegiNext.Application.Presets;

internal sealed record EffectLibraryManifest
{
    [JsonRequired]
    public int Version { get; init; } = 2;
    [JsonRequired]
    public Guid Revision { get; init; }
    [JsonRequired]
    public ImmutableArray<string> Styles { get; init; } = [];
    [JsonRequired]
    public ImmutableArray<string> Effects { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<string> Blocks { get; init; }
    [JsonRequired]
    public ImmutableArray<FontFamilyReference> FontFamilies { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<SpeakerVoiceProfileReference> Voices { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool LegacyVoicesMigrated { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<string> ExportPresets { get; init; }
}
