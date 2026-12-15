using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Application.ColorTags;

/// <summary>Versioned library documents with personal color markers; projects retain independent definition of snapshots.</summary>
public sealed record SubtitleColorTagLibraryDocument
{
    public int Version { get; init; } = 1;
    public ImmutableArray<SubtitleColorTag> Tags { get; init; } = [];
}
