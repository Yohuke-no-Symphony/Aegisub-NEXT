using AegiNext.Core.Projects;

namespace AegiNext.Application.Speakers;

/// <summary>Roles and scenarios that are fixed for a single analysis task.</summary>
public sealed record SpeakerVoiceSample(ProjectSpeaker Speaker, string AudioPath);
