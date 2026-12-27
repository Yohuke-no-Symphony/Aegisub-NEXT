using System.Collections.Immutable;

namespace AegiNext.Application.EffectDesigns;

public sealed record EffectDesignBatch(Guid BatchId, DateTimeOffset CreatedAt, BlockVersion Target,
    ImmutableArray<EffectDesignBatchItem> Items);
