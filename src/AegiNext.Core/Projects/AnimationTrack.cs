using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace AegiNext.Core.Projects;

/// <summary>Animations of the same complete target; transform operations that strictly increase keyframes and preserve the original order are mutually exclusive.</summary>
[method: JsonConstructor]
public sealed record AnimationTrack(AnimationTrackTarget Target, ImmutableArray<Keyframe> Keyframes)
{
    public AnimationValue? InitialValue { get; init; }
    public ImmutableArray<AnimationTransformOperation> Transforms { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public AnimationColorSpace ColorSpace { get; init; }

    [JsonIgnore]
    public bool IsOrdered => !Transforms.IsDefaultOrEmpty;

    [JsonIgnore]
    public AnimationProperty Property => Target.Property;

    /// <summary>Create a regular attribute track that does not carry node identifiers.</summary>
    public AnimationTrack(AnimationProperty property, ImmutableArray<Keyframe> keyframes)
        : this(new AnimationTrackTarget(property), keyframes)
    {
    }
}
