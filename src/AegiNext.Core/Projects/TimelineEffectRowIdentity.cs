using System.Text.Json.Serialization;

namespace AegiNext.Core.Projects;

/// <summary>The stable identity of a timeline animation row within a clip; choose either the complete native target or the effect instance identifier.</summary>
public sealed record TimelineEffectRowIdentity(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AnimationTrackTarget? Target = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? InstanceId = null)
{
    /// <summary>Verify the shape of the identity. It is not required that the target still exists during this period.</summary>
    public void Validate()
    {
        if (Target.HasValue == InstanceId.HasValue || InstanceId == Guid.Empty)
        {
            throw new InvalidDataException("An animation row identity must contain a complete target or a valid effect instance ID.");
        }
        if (Target is { } target)
        {
            SubtitleAnimationTargetValidation.ValidateIdentity(target);
        }
    }
}
