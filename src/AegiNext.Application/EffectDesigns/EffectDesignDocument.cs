using System.Collections.Immutable;

namespace AegiNext.Application.EffectDesigns;

public sealed record EffectDesignDocument
{
    public Guid WorkId { get; init; } = Guid.NewGuid();

    public string Name { get; init; } = "";

    public ImmutableArray<EffectDesignNode> Nodes { get; init; } = [];

    public Guid? SelectedId { get; init; }

    public ImmutableArray<Guid> Collapsed { get; init; } = [];

    public ImmutableDictionary<Guid, string> Drafts { get; init; } = ImmutableDictionary<Guid, string>.Empty;
}
