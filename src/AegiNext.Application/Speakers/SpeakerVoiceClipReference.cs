using System.Text.Json.Serialization;

namespace AegiNext.Application.Speakers;

internal sealed record SpeakerVoiceClipReference(
    [property: JsonRequired] string Sha256,
    [property: JsonRequired] DateTimeOffset AddedAtUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SpeakerVoiceOrigin? Origin = null);
