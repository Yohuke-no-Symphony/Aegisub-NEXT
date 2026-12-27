using System.Collections.Immutable;

namespace AegiNext.Application.EffectDesigns;

internal sealed record EffectDesignBlockLibrary(int SchemaVersion, ImmutableArray<BlockVersion> Versions);
