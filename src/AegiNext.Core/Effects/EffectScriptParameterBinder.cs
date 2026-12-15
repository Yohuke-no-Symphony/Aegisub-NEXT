using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Core.Effects;

/// <summary>Bind the declaration default values and application parameters as verifiable, immutable inputs.</summary>
public static class EffectScriptParameterBinder
{
    /// <summary>Fill in default values. Unknown parameters, parameters of incorrect types, and values that do not belong to the allowed range are rejected.</summary>
    public static ImmutableDictionary<string, EffectScriptParameterValue> Bind(EffectScript script,
        IReadOnlyDictionary<string, EffectScriptParameterValue>? values = null)
    {
        ArgumentNullException.ThrowIfNull(script);
        var result = ImmutableDictionary.CreateBuilder<string, EffectScriptParameterValue>(StringComparer.Ordinal);
        foreach (var parameter in script.Parameters)
        {
            var value = values is not null && values.TryGetValue(parameter.Name, out var supplied) ? supplied : parameter.DefaultValue;
            Validate(value, parameter.Line, parameter.Column);
            if (value.Kind != parameter.Kind || !parameter.Options.IsEmpty && !parameter.Options.Any(option => option.Value == value))
            {
                throw new EffectScriptException($"The parameter {parameter.Name} has an incorrect type or does not belong to the options category.", parameter.Line, parameter.Column);
            }
            result.Add(parameter.Name, value);
        }
        if (values is not null && values.Keys.Any(key => !result.ContainsKey(key)))
        {
            throw new EffectScriptException("There are parameters that have not been declared.");
        }
        return result.ToImmutable();
    }

    /// <summary>Verify the labels, dimensions, and constraints of the independent parameter values.</summary>
    public static void Validate(EffectScriptParameterValue value, int line = 0, int column = 1)
    {
        if (value is null || !Enum.IsDefined(value.Kind))
        {
            throw new EffectScriptException("The parameter value or type is invalid.", line, column);
        }
        var animationKind = value.Kind switch
        {
            EffectScriptParameterKind.VECTOR2 => AnimationValueKind.VECTOR,
            EffectScriptParameterKind.VECTOR3 => AnimationValueKind.VECTOR3,
            EffectScriptParameterKind.COLOR => AnimationValueKind.COLOR,
            _ => (AnimationValueKind?)null
        };
        if (animationKind is { } expected && (value.Animation is not { } animation || animation.Kind != expected ||
            Enumerable.Range(0, animation.ComponentCount).Any(index => !double.IsFinite(animation.GetComponent(index)))) ||
            animationKind is null && value.Animation.HasValue || value.Kind == EffectScriptParameterKind.STRING && value.Text is null ||
            value.Kind != EffectScriptParameterKind.STRING && value.Text is not null ||
            value.Kind != EffectScriptParameterKind.NUMBER && value.Number != 0 ||
            value.Kind != EffectScriptParameterKind.DURATION && value.Duration != default ||
            value.Kind != EffectScriptParameterKind.BOOLEAN && value.Boolean)
        {
            throw new EffectScriptException("The parameter payload does not match the declared type.", line, column);
        }
        if (value.Text is { } text)
        {
            try
            {
                ProjectValidator.ValidateText(text);
            }
            catch (InvalidDataException error)
            {
                throw new EffectScriptException("The parameter text contains invalid Unicode characters.", line, column, error);
            }
        }
    }
}
