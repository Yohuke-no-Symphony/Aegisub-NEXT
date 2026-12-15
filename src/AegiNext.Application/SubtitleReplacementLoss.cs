using System.Collections.Immutable;

namespace AegiNext.Application;

/// <summary>The original subtitle identity and corresponding data fields cannot be retained when re-creating the subtitle.</summary>
public sealed record SubtitleReplacementLoss(Guid SubtitleId, ImmutableArray<string> Fields);
