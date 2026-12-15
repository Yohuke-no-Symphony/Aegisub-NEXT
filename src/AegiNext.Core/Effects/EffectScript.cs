using System.Collections.Immutable;

namespace AegiNext.Core.Effects;

/// <summary>Declarative effect scripts; only describe keyframes of time periods and attributes, without executing any general code.</summary>
public sealed record EffectScript(string Id, EffectScriptShortClipPolicy ShortClipPolicy,
    ImmutableArray<EffectScriptSegment> Segments)
{
    public ImmutableArray<EffectScriptParameter> Parameters { get; init; } = [];
    public ImmutableArray<EffectScriptStatement> Statements { get; init; } = [];
    public int Version { get; init; } = 1;
    public ImmutableArray<EffectScriptScope> Scopes { get; init; } = [];
}
