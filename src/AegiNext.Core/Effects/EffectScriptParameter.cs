using System.Collections.Immutable;

namespace AegiNext.Core.Effects;

/// <summary>Parameters and options related to source code declarations. The `Options` field specifies the input values, while the `Suggestions` field allows for custom values of the same type.</summary>
public sealed record EffectScriptParameter(string Name, EffectScriptParameterValue DefaultValue,
    ImmutableArray<EffectScriptParameterChoice> Options, ImmutableArray<EffectScriptParameterChoice> Suggestions,
    int Line = 0, int Column = 1)
{
    public string? Label { get; init; }
    public EffectScriptParameterKind Kind => DefaultValue.Kind;
}
