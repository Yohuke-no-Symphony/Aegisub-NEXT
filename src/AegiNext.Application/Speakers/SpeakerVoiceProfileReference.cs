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
    [JsonIgnore]
    public ProjectSpeaker Speaker => new() { Id = Id, Name = Name, Color = Color };
}
