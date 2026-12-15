using System.Collections.Immutable;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Effects;

internal sealed record EffectScriptBoundGroup(Guid? RangeId, ImmutableArray<EffectScriptBoundSegment> Segments,
    MediaTimeRange? Timing);
