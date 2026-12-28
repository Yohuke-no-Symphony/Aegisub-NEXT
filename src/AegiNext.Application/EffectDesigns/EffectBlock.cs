using System.Collections.Immutable;

namespace AegiNext.Application.EffectDesigns;

/// <summary>A reusable, self-contained group of design nodes in the effect library.</summary>
public sealed record EffectBlock
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Name { get; init; } = "";

    public string Color { get; init; } = "";

    public ImmutableArray<EffectDesignNode> Nodes { get; init; } = [];

    public ImmutableArray<BlockPort> Ports { get; init; } = [];
}
