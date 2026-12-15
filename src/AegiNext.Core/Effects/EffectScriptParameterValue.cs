using System.Globalization;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Effects;

/// <summary>Immutable parameter values with explicit types; expressions are calculated using precise rational numbers.</summary>
public sealed record EffectScriptParameterValue(EffectScriptParameterKind Kind)
{
    public decimal Number { get; init; }
    public MediaTime Duration { get; init; }
    public bool Boolean { get; init; }
    public string? Text { get; init; }
    public AnimationValue? Animation { get; init; }

    /// <summary>Create numerical parameters.</summary>
    public static EffectScriptParameterValue FromNumber(decimal value) => new(EffectScriptParameterKind.NUMBER) { Number = value };

    /// <summary>Create parameters with precise durations.</summary>
    public static EffectScriptParameterValue FromDuration(MediaTime value) => new(EffectScriptParameterKind.DURATION) { Duration = value };

    /// <summary>Create boolean parameters.</summary>
    public static EffectScriptParameterValue FromBoolean(bool value) => new(EffectScriptParameterKind.BOOLEAN) { Boolean = value };

    /// <summary>Create text or enumeration parameters.</summary>
    public static EffectScriptParameterValue FromString(string value) => new(EffectScriptParameterKind.STRING) { Text = value };

    /// <summary>Create vector or linear color parameters.</summary>
    public static EffectScriptParameterValue FromAnimation(AnimationValue value) => new(value.Kind switch
    {
        AnimationValueKind.VECTOR => EffectScriptParameterKind.VECTOR2,
        AnimationValueKind.VECTOR3 => EffectScriptParameterKind.VECTOR3,
        AnimationValueKind.COLOR => EffectScriptParameterKind.COLOR,
        _ => throw new ArgumentException("The animation value for parameters should be a vector or color.", nameof(value))
    }) { Animation = value };

    /// <summary>Parsing scalar variables that do not contain variables.</summary>
    public static EffectScriptParameterValue Parse(string literal)
    {
        try
        {
            return EffectScriptV3Parser.ParseConstant(literal);
        }
        catch (Exception error) when (error is OverflowException or DivideByZeroException or InvalidOperationException or System.Text.Json.JsonException or InvalidDataException)
        {
            throw new EffectScriptException("The parameter value is invalid: " + error.Message, innerException: error);
        }
    }

    /// <summary>The output contains parameters that can be re-parse.</summary>
    public string ToSource()
    {
        return Kind switch
        {
            EffectScriptParameterKind.NUMBER => Number.ToString("G29", CultureInfo.InvariantCulture),
            EffectScriptParameterKind.DURATION => FormatDuration(),
            EffectScriptParameterKind.BOOLEAN => Boolean ? "true" : "false",
            EffectScriptParameterKind.STRING => Text is null ? "null" : "\"" + System.Text.Json.JsonEncodedText.Encode(Text) + "\"",
            _ => (Kind == EffectScriptParameterKind.COLOR ? "rgba" : Kind == EffectScriptParameterKind.VECTOR3 ? "vec3" : "vec2") +
                "(" + string.Join(", ", Enumerable.Range(0, Animation!.Value.ComponentCount)
                    .Select(index => FormatComponent(Animation.Value.GetComponent(index)))) + ")"
        };
    }

    private string FormatDuration()
    {
        var seconds = (decimal)Duration.Numerator / Duration.Denominator;
        return EffectScriptRational.From(seconds) == EffectScriptRational.From(Duration)
            ? seconds.ToString("G29", CultureInfo.InvariantCulture) + "s"
            : string.Create(CultureInfo.InvariantCulture, $"({Duration.Numerator}s / {Duration.Denominator})");
    }

    private static string FormatComponent(double value) => value == 0 ? "0" : value.ToString("R", CultureInfo.InvariantCulture);
}
