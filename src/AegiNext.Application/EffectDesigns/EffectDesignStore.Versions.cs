using System.Collections.Immutable;
using System.Text.Json.Serialization.Metadata;

namespace AegiNext.Application.EffectDesigns;

public sealed partial class EffectDesignStore
{
    private static readonly JsonTypeInfo<EffectDesignBlockLibrary> libraryType =
        EffectDesignStorage.Metadata<EffectDesignBlockLibrary>(EffectDesignBlocksJsonContext.Default);

    private string LibraryPath => Path.Combine(DirectoryPath, "blocks.json");

    public async Task<ImmutableArray<BlockVersion>> ListVersionsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(LibraryPath))
        {
            return [];
        }
        var library = await EffectDesignStorage.ReadAsync(LibraryPath, libraryType, cancellationToken).ConfigureAwait(false);
        if (library.SchemaVersion != 1 || library.Versions.IsDefault)
        {
            throw new InvalidDataException("Unsupported block library format.");
        }
        EffectDesignValidation.ValidateVersions(library.Versions);
        _ = EffectDesignDependencies.Order(library.Versions, library.Versions.Select(v => v.VersionId));
        return library.Versions;
    }

    public Task<BlockVersion> AddVersionAsync(BlockVersion version, CancellationToken cancellationToken = default)
    {
        return AddVersionAsync(version, [], cancellationToken);
    }

    /// <summary>Commit a new immutable definition and all required nested definitions in one replacement.</summary>
    public async Task<BlockVersion> AddVersionAsync(BlockVersion version, ImmutableArray<BlockVersion> versions,
        CancellationToken cancellationToken = default)
    {
        using var lease = await AcquireAsync(cancellationToken).ConfigureAwait(false);
        var existing = await ListVersionsAsync(cancellationToken).ConfigureAwait(false);
        var (catalog, root) = EffectDesignDependencies.Include(existing, version, versions);
        if (catalog.Length != existing.Length)
        {
            await EffectDesignStorage.WriteAsync(LibraryPath, new EffectDesignBlockLibrary(1, catalog),
                libraryType, cancellationToken).ConfigureAwait(false);
        }
        return root;
    }

    /// <summary>Resolve imported definitions against the local catalog without adding anything to the personal library.</summary>
    public async Task<EffectDesignDocument> ResolveVersionsAsync(EffectDesignDocument document,
        CancellationToken cancellationToken = default)
    {
        var required = EffectDesignBlocks.RequiredVersions(document);
        var existing = await ListVersionsAsync(cancellationToken).ConfigureAwait(false);
        var (_, mapping) = EffectDesignDependencies.Merge(existing, required);
        return document with
        {
            Nodes = EffectDesignDependencies.Redirect(document.Nodes, mapping),
            Versions = [.. mapping.Values.DistinctBy(v => v.VersionId)]
        };
    }
}
