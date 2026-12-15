using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Application.Speakers;

/// <summary>Individual roles and a set of committed solo speakers. The project holds its own speaker information.</summary>
public sealed record SpeakerVoiceProfile(ProjectSpeaker Speaker, ImmutableArray<SpeakerVoiceClip> Samples);
