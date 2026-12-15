using AegiNext.Core.Timing;
using System.Text.Json.Serialization;

namespace AegiNext.Core.Projects;

/// <summary>The native transform operation that evaluates values in the order of the track array; the stable flag is used for editing, and the time is represented by the content clock.</summary>
public sealed record AnimationTransformOperation(Guid Id, MediaTime Start, MediaTime End, AnimationValue Value, double Acceleration = 1)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ComponentMask { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public AnimationTransformMode Mode { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AnimationCurve? Curve { get; init; }
}
