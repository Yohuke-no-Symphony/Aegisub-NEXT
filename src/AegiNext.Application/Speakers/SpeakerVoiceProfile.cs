using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Application.Speakers;

/// <summary>个人角色和已提交的一组独讲话样。工程持有自己的说话人信息。</summary>
public sealed record SpeakerVoiceProfile(ProjectSpeaker Speaker, ImmutableArray<SpeakerVoiceClip> Samples);
