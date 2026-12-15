using System.Collections.Immutable;
using AegiNext.Core.Effects;

namespace AegiNext.Desktop.Editing;

/// <summary>The draft of the compose template parameters is captured atomically, along with a complete set of strongly typed parameters.</summary>
public sealed class EffectScriptParameterDraftSet
{
    private readonly EffectScript script;

    /// <summary>Analyze the source code and apply persistent parameters or template defaults as needed.</summary>
    public EffectScriptParameterDraftSet(string source, IReadOnlyDictionary<string, EffectScriptParameterValue>? values = null)
    {
        script = EffectScriptParser.Parse(source);
        var bound = EffectScriptParameterBinder.Bind(script, values);
        Rows = script.Parameters.Select(parameter => new EffectScriptParameterDraft(parameter, bound[parameter.Name])).ToArray();
        foreach (var row in Rows)
        {
            row.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? Changed;
    public IReadOnlyList<EffectScriptParameterDraft> Rows { get; }
    public bool IsDirty => Rows.Any(row => row.IsDirty);
    public string? InvalidFieldKey => Rows.FirstOrDefault(row => row.Error is not null)?.InvalidFieldKey;

    internal void RestoreInvalidNumbers(List<string> restored)
    {
        foreach (var row in Rows)
        {
            row.RestoreInvalidNumber(restored);
        }
    }

    /// <summary>When all fields are valid, immutable parameters with default values are returned. In case of failure, the original values remain unchanged.</summary>
    public bool TryCapture(out ImmutableDictionary<string, EffectScriptParameterValue> values)
    {
        var builder = ImmutableDictionary.CreateBuilder<string, EffectScriptParameterValue>(StringComparer.Ordinal);
        var valid = true;
        foreach (var row in Rows)
        {
            if (row.TryGetValue(out var value))
            {
                builder[row.Name] = value;
            }
            else
            {
                valid = false;
            }
        }
        values = valid ? EffectScriptParameterBinder.Bind(script, builder) : ImmutableDictionary<string, EffectScriptParameterValue>.Empty;
        return valid;
    }

    /// <summary>Accept the parameters that have been successfully committed and clear their draft dirty states.</summary>
    public void Accept(IReadOnlyDictionary<string, EffectScriptParameterValue> values)
    {
        foreach (var row in Rows)
        {
            row.Accept(values.TryGetValue(row.Name, out var value) ? value : row.Definition.DefaultValue);
        }
    }

    /// <summary>Restore all parameters to the default values specified in the template.</summary>
    public void ResetDefaults()
    {
        foreach (var row in Rows)
        {
            row.Choose(new(row.Label, row.Definition.DefaultValue));
        }
    }
}
