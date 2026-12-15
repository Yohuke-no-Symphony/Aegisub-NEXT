using System.Text.Json.Serialization;

namespace AegiNext.Core.Projects;

/// <summary>The complete identity of the animation track; node attributes use stable node identifiers, and ordinary attributes do not carry nodes.</summary>
public readonly record struct AnimationTrackTarget(AnimationProperty Property, Guid? NodeId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? TextRangeId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] SubtitleAnimationState State = SubtitleAnimationState.NORMAL);
