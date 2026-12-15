using System.Collections.Immutable;

namespace AegiNext.Core.Projects;

/// <summary>The closed mask has a stable identifier and an ordered structure of nodes, with the last node connected to the first node.</summary>
public sealed record MaskContour
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public ImmutableArray<MaskNode> Nodes { get; init; } = [];
}
