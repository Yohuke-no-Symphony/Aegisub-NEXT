namespace AegiNext.Core.Projects;

/// <summary>The stability of the timeline effect is determined by both the clip it belongs to and the overall animation goal.</summary>
public sealed record TimelineEffectClipId(Guid LayerId, AnimationTrackTarget Target, Guid? InstanceId = null);
