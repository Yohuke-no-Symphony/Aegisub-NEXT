using AegiNext.Core.Projects;

namespace AegiNext.Application.Speakers;

/// <summary>One normalized recording frozen for an analysis task.</summary>
public sealed record SpeakerVoiceSample(ProjectSpeaker Speaker, string AudioPath)
{
    public string? Sha256 { get; init; }
}
