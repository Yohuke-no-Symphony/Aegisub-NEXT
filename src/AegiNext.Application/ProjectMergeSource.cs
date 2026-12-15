using AegiNext.Core.Projects;

namespace AegiNext.Application;

/// <summary>Immutable snapshots of projects, source names, and resource parsing directories that are to be merged; the merging operation itself does not access the file system.</summary>
public sealed record ProjectMergeSource(ProjectDocument Document, string Name, string Directory);
