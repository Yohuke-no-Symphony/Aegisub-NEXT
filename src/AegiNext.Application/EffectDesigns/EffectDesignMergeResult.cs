using System.Collections.Immutable;

namespace AegiNext.Application.EffectDesigns;

public sealed record EffectDesignMergeResult(EffectDesignNode Node, ImmutableArray<EffectDesignConflict> Conflicts);
