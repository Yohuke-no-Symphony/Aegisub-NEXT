using AegiNext.Core.Projects;

namespace AegiNext.Application.Speakers;

/// <summary>固定到一次分析任务的角色和独讲话样。</summary>
public sealed record SpeakerVoiceSample(ProjectSpeaker Speaker, string AudioPath);
