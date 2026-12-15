using System.Text.Json.Serialization;

namespace AegiNext.Core.Projects;

/// <summary>Independent interpolation and trim phase for multi-component animations; preserves the accurate results of old channel animations.</summary>
public sealed record AnimationCurve(KeyframeInterpolation Interpolation, double CurveStart = 0, double CurveEnd = 1)
{
    public double Exponent { get; init; } = 1;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Reverse { get; init; }
}
