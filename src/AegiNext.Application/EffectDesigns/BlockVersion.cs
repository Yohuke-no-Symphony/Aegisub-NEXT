using System.Collections.Immutable;

namespace AegiNext.Application.EffectDesigns;

public sealed record BlockVersion
{
    public Guid VersionId { get; init; } = Guid.NewGuid();

    public Guid BlockId { get; init; } = Guid.NewGuid();

    public Guid BranchId { get; init; } = Guid.NewGuid();

    public string Version { get; init; } = "1.0";

    public string Name { get; init; } = "";

    public string Color { get; init; } = "";

    public ImmutableArray<EffectDesignNode> Nodes { get; init; } = [];

    public ImmutableArray<BlockPort> Ports { get; init; } = [];
}
