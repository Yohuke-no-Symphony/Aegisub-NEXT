using AegiNext.Core.Projects;

namespace AegiNext.Application;

/// <summary>A new project that has been atomically committed to the independent project directory.</summary>
public sealed record CreatedProject(string Path, ProjectDocument Document);
