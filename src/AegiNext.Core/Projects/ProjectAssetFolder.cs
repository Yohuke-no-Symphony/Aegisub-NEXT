namespace AegiNext.Core.Projects;

/// <summary>Logical material folder; an empty parent directory indicates the root directory of the material library.</summary>
public sealed record ProjectAssetFolder(Guid Id, string Name, Guid? ParentId = null);
