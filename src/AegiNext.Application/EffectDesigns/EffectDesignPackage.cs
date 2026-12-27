using System.Collections.Immutable;
using System.Text.Json.Serialization.Metadata;

namespace AegiNext.Application.EffectDesigns;

/// <summary>Portable design and block packages contain data only. Importing never grants permission to update a preset.</summary>
public static class EffectDesignPackage
{
    private static readonly JsonTypeInfo<EffectDesignWorkPackage> workType =
        EffectDesignStorage.Metadata<EffectDesignWorkPackage>(EffectDesignPackageJsonContext.Default);
    private static readonly JsonTypeInfo<EffectDesignBlockPackage> blockType =
        EffectDesignStorage.Metadata<EffectDesignBlockPackage>(EffectDesignPackageJsonContext.Default);

    public static Task WriteAsync(string path, EffectDesignDocument document, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var required = EffectDesignBlocks.RequiredVersions(document);
        EffectDesignDependencies.ValidatePorts(document.Nodes, []);
        var portable = EffectDesignStore.AsNewWork(document) with { Versions = required };
        return EffectDesignStorage.WriteAsync(path, new EffectDesignWorkPackage(1, portable), workType, cancellationToken);
    }

    public static async Task<EffectDesignDocument> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        var package = await EffectDesignStorage.ReadAsync(path, workType, cancellationToken).ConfigureAwait(false);
        if (package.SchemaVersion != 1 || package.Document is null)
        {
            throw new InvalidDataException("Unsupported effect design package.");
        }
        var document = package.Document;
        var required = EffectDesignBlocks.RequiredVersions(document);
        EffectDesignDependencies.ValidatePorts(document.Nodes, []);
        if (required.Length != document.Versions.Length)
        {
            throw new InvalidDataException("The design package contains unreferenced definitions.");
        }
        return EffectDesignStore.AsNewWork(document) with { Versions = required };
    }

    public static Task WriteBlockAsync(string path, BlockVersion version, ImmutableArray<BlockVersion> versions,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (catalog, root) = EffectDesignDependencies.Include([], version, versions);
        var package = new EffectDesignBlockPackage(1, root, [.. catalog.Where(v => v.VersionId != root.VersionId)]);
        return EffectDesignStorage.WriteAsync(path, package, blockType, cancellationToken);
    }

    public static async Task<EffectDesignBlockPackage> ReadBlockAsync(string path, CancellationToken cancellationToken = default)
    {
        var package = await EffectDesignStorage.ReadAsync(path, blockType, cancellationToken).ConfigureAwait(false);
        if (package.SchemaVersion != 1 || package.Root is null || package.Versions.IsDefault)
        {
            throw new InvalidDataException("Unsupported block package.");
        }
        var all = package.Versions.Add(package.Root);
        if (EffectDesignDependencies.Order(all, [package.Root.VersionId]).Length != all.Length)
        {
            throw new InvalidDataException("The block package contains unreferenced definitions.");
        }
        return package;
    }
}
