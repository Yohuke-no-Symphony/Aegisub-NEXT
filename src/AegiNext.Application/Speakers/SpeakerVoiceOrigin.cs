using System.Text.Json.Serialization;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Application.Speakers;

/// <summary>Original media name and optional timeline excerpt, independent of the stored recording.</summary>
public sealed record SpeakerVoiceOrigin(
    SpeakerVoiceOriginKind Kind,
    string FileName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MediaTime? Start = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MediaTime? End = null)
{
    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(FileName) || FileName.Length > 1024 || FileName is "." or ".." ||
            FileName.AsSpan().ContainsAny('/', '\\') || FileName.Any(char.IsControl))
        {
            throw new InvalidDataException("A voice sample origin must contain only the original file name.");
        }
        ProjectValidator.ValidateText(FileName);
        var valid = Kind switch
        {
            SpeakerVoiceOriginKind.FILE => Start is null && End is null,
            SpeakerVoiceOriginKind.RANGE or SpeakerVoiceOriginKind.UTTERANCE =>
                Start is { } start && End is { } end && start >= MediaTime.Zero && end > start &&
                end <= MediaTime.FromTimeSpan(TimeSpan.MaxValue) && end - start <= new MediaTime(SpeakerVoicePcm.MAXIMUM_SECONDS),
            _ => false
        };
        if (!valid)
        {
            throw new InvalidDataException("The voice sample origin kind or excerpt is invalid.");
        }
    }
}
