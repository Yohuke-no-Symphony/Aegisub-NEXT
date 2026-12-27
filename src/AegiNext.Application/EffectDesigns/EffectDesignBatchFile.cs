using System.Collections.Immutable;

namespace AegiNext.Application.EffectDesigns;

internal sealed record EffectDesignBatchFile(int SchemaVersion, EffectDesignBatch Batch,
    ImmutableArray<BlockVersion> Dependencies, ImmutableArray<EffectDesignDocument> Originals,
    ImmutableDictionary<Guid, Guid> Revisions, Guid? PendingWorkId, Guid? PendingRevision,
    ImmutableArray<EffectDesignBatchItem> PendingItems);
