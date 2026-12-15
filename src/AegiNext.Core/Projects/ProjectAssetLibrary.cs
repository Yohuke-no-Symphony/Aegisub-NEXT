using System.Collections.Immutable;

namespace AegiNext.Core.Projects;

/// <summary>The logical classification of project materials and the strategy for importing new images do not represent the disk directory structure.</summary>
public sealed record ProjectAssetLibrary
{
    public bool AutoCopyToSources { get; init; } = true;
    public ImmutableArray<ProjectAssetFolder> Folders { get; init; } = [];
    public ImmutableArray<ProjectAssetLibraryItem> Items { get; init; } = [];
}
