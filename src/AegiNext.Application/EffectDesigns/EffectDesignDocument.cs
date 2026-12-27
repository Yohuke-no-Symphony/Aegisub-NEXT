using System.Collections.Immutable;

namespace AegiNext.Application.EffectDesigns;

public sealed record EffectDesignDocument
{
    public Guid WorkId { get; init; } = Guid.NewGuid();

    public Guid Revision { get; init; }

    public int SchemaVersion { get; init; } = 1;

    public string Name { get; init; } = "";

    public ImmutableArray<EffectDesignNode> Nodes { get; init; } = [];

    public ImmutableArray<BlockVersion> Versions { get; init; } = [];

    public Guid? PresetId { get; init; }

    public string? PublishedSource { get; init; }

    public string? PublishedName { get; init; }

    public Guid? SelectedId { get; init; }

    public ImmutableArray<Guid> Collapsed { get; init; } = [];

    public ImmutableDictionary<Guid, string> Drafts { get; init; } = ImmutableDictionary<Guid, string>.Empty;
}
