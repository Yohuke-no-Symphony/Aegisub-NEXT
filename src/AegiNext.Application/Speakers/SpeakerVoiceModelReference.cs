using System.Text.Json.Serialization;

namespace AegiNext.Application.Speakers;

internal sealed record SpeakerVoiceModelReference(Guid Id, int Version, string Sha256, DateTimeOffset CreatedAtUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsImported = false)
{
    internal void Validate()
    {
        SpeakerVoiceModelStore.RequireDigest(Sha256);
        if (Id == Guid.Empty || Version <= 0 || CreatedAtUtc == default || CreatedAtUtc.Offset != TimeSpan.Zero)
        {
            throw new InvalidDataException("A voice model reference is invalid.");
        }
    }
}
