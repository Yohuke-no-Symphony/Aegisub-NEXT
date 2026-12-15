using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

/// <summary>The complete project snapshot that needs to be committed, the subtitle identity created in the order of requests, and the replacement for losses.</summary>
public sealed record SubtitleBatchResult(ProjectDocument Document, ImmutableArray<Guid> SubtitleIds,
    ImmutableArray<SubtitleReplacementLoss> Losses);
