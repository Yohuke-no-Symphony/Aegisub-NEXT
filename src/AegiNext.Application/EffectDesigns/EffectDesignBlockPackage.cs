using System.Collections.Immutable;

namespace AegiNext.Application.EffectDesigns;

public sealed record EffectDesignBlockPackage(int SchemaVersion, BlockVersion Root, ImmutableArray<BlockVersion> Versions);
