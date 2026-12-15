namespace AegiNext.Core.Projects;

/// <summary>Project resources' position and content fingerprints; images explicitly distinguish between managed copies and relative or absolute file links.</summary>
public sealed record ProjectAsset(Guid Id, ProjectAssetKind Kind, string RelativePath, string? Sha256 = null,
    string? ExternalPath = null, ProjectAssetStorage Storage = ProjectAssetStorage.MANAGED);
