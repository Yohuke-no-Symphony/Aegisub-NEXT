using System.Collections.Immutable;
using System.Text.Json.Serialization;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Projects;

/// <summary>The complete attributes of the keyframe for the relative layer content clock; the primary interpolation controls the first component and serves as the default curve for the other components.</summary>
public sealed record Keyframe(MediaTime Time, AnimationValue Value, KeyframeInterpolation Interpolation = KeyframeInterpolation.LINEAR)
{
    public double CurveStart { get; init; }
    public double CurveEnd { get; init; } = 1;
    public double Exponent { get; init; } = 1;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Reverse { get; init; }
    public ImmutableArray<AnimationCurve?> ComponentCurves { get; init; } = [];

    [JsonIgnore]
    public AnimationCurve? VectorCurve
    {
        get => ComponentCurves.Length == 1 ? ComponentCurves[0] : null;
        init => ComponentCurves = value is null ? [] : [value];
    }

    /// <summary>Read the valid curves for the specified components, including the independent interpolations and trimming phases retained during migration.</summary>
    public AnimationCurve GetCurve(int component)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(component);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(component, Value.ComponentCount);
        return component > 0 && !ComponentCurves.IsDefaultOrEmpty && ComponentCurves[component - 1] is { } curve
            ? curve : new(Interpolation, CurveStart, CurveEnd) { Exponent = Exponent, Reverse = Reverse };
    }
}
