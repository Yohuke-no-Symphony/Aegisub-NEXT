using System.Collections.Immutable;

namespace AegiNext.Core.Effects;

/// <summary>A declarative grouping definition of the scope of action; fixed blocks are counted based on complete grapheme counts, with separators being decoded text constants.</summary>
public sealed record EffectScriptUnit(EffectScriptUnitKind Kind)
{
    public int Count { get; init; } = 1;
    public ImmutableArray<string> Delimiters { get; init; } = [];
}
