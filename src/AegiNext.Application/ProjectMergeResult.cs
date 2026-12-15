using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

/// <summary>Merge the complete snapshot with the identities imported in order of their source; the layer identities include all child nodes arranged in a sequential manner.</summary>
public sealed record ProjectMergeResult(
    ProjectDocument Document,
    ImmutableArray<Guid> ImportedTrackIds,
    ImmutableArray<Guid> ImportedLayerIds,
    ImmutableArray<Guid> ImportedSubtitleIds);
