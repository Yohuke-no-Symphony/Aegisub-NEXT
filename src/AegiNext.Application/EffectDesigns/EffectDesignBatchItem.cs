using System.Collections.Immutable;

namespace AegiNext.Application.EffectDesigns;

public sealed record EffectDesignBatchItem(Guid WorkId, string WorkName, Guid NodeId,
    ImmutableArray<EffectDesignConflict> Conflicts, bool Applied = false, bool RolledBack = false, bool Skipped = false);
