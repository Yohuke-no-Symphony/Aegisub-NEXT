namespace AegiNext.Core.Projects;

/// <summary>Independent material items that reference physical resources are used. The names and folders remain unchanged; the resource files themselves do not change.</summary>
public sealed record ProjectAssetLibraryItem(Guid Id, Guid AssetId, string Name, Guid? FolderId = null);
