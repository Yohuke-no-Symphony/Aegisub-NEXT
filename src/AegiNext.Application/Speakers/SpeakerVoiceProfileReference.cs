using System.Collections.Immutable;
using System.Text.Json.Serialization;
using AegiNext.Core.Projects;

namespace AegiNext.Application.Speakers;

internal sealed record SpeakerVoiceProfileReference(
    [property: JsonRequired] Guid Id,
    [property: JsonRequired] string Name,
    [property: JsonRequired] string Color,
    [property: JsonRequired] ImmutableArray<SpeakerVoiceClipReference> Samples)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<SpeakerVoiceModelReference> Models { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? ActiveModelId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int LastModelVersion { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Scope { get; init; }

    [JsonIgnore]
    public ProjectSpeaker Speaker => new() { Id = Id, Name = Name, Color = Color };
}
