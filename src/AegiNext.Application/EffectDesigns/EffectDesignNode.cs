using System.Collections.Immutable;

namespace AegiNext.Application.EffectDesigns;

public sealed record EffectDesignNode
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Kind { get; init; } = "";

    public string Text { get; init; } = "";

    public bool HasElse { get; init; }

    public ImmutableArray<EffectDesignNode> Children { get; init; } = [];

    public ImmutableArray<EffectDesignNode> Alternative { get; init; } = [];

    public Guid? VersionId { get; init; }

    public Guid? OriginId { get; init; }

    public ImmutableArray<BlockPort> Ports { get; init; } = [];
}
