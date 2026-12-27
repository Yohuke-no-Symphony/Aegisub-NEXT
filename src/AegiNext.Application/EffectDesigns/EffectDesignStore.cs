using System.Collections.Immutable;
using AegiNext.Application.Presets;

namespace AegiNext.Application.EffectDesigns;

/// <summary>Stores editable works independently of the preset library and the open project.</summary>
public sealed partial class EffectDesignStore
{
    private static readonly System.Text.Json.Serialization.Metadata.JsonTypeInfo<EffectDesignDocument> documentType =
        EffectDesignStorage.Metadata<EffectDesignDocument>(EffectDesignJsonContext.Default);

    public EffectDesignStore(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        if (!Path.IsPathFullyQualified(directoryPath))
        {
            throw new ArgumentException("An absolute effect design directory is required.", nameof(directoryPath));
        }
        DirectoryPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directoryPath));
    }

    public string DirectoryPath { get; }

    public bool IsManagedPath(string path)
    {
        var root = EffectLibraryPath.ResolvePhysicalPath(DirectoryPath);
        var destination = EffectLibraryPath.ResolvePhysicalPath(path);
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return destination.Equals(root, comparison) || destination.StartsWith(root + Path.DirectorySeparatorChar, comparison);
    }

    public async Task<EffectDesignDocument> SaveAsync(EffectDesignDocument document, CancellationToken cancellationToken = default)
    {
        EffectDesignValidation.Validate(document);
        using var lease = await AcquireAsync(cancellationToken).ConfigureAwait(false);
        return await SaveLockedAsync(document, Guid.NewGuid(), cancellationToken).ConfigureAwait(false);
    }

    public Task<EffectDesignDocument> LoadAsync(Guid workId, CancellationToken cancellationToken = default)
    {
        return ReadWorkAsync(WorkPath(workId), workId, cancellationToken);
    }

    public async Task<ImmutableArray<EffectDesignDocument>> ListAsync(CancellationToken cancellationToken = default)
    {
        var (works, _) = await ScanAsync(cancellationToken).ConfigureAwait(false);
        return works;
    }

    public async Task<ImmutableArray<Guid>> ListDamagedAsync(CancellationToken cancellationToken = default)
    {
        var (_, damaged) = await ScanAsync(cancellationToken).ConfigureAwait(false);
        return damaged;
    }

    /// <summary>Recover the last known good revision as a new local work. Never replace a damaged or newer-format file.</summary>
    public async Task<EffectDesignDocument> RecoverCopyAsync(Guid workId, CancellationToken cancellationToken = default)
    {
        var document = await ReadWorkAsync(WorkPath(workId) + ".bak", workId, cancellationToken).ConfigureAwait(false);
        return AsNewWork(document);
    }

    internal static EffectDesignDocument AsNewWork(EffectDesignDocument document)
    {
        return document with
        {
            WorkId = Guid.NewGuid(),
            Revision = Guid.Empty,
            PresetId = null,
            PublishedName = null,
            PublishedSource = null
        };
    }

    internal Task<FileStream> AcquireAsync(CancellationToken cancellationToken)
    {
        var path = Path.Combine(DirectoryPath, ".lock");
        EffectDesignStorage.RejectLink(path);
        return EffectLibraryFileLease.AcquireAsync(path, cancellationToken);
    }

    internal async Task<EffectDesignDocument> SaveLockedAsync(EffectDesignDocument document, Guid revision,
        CancellationToken cancellationToken)
    {
        EffectDesignValidation.Validate(document);
        var path = WorkPath(document.WorkId);
        var previous = File.Exists(path)
            ? await ReadWorkAsync(path, document.WorkId, cancellationToken).ConfigureAwait(false)
            : null;
        if (document.Revision != (previous?.Revision ?? Guid.Empty))
        {
            throw new InvalidOperationException("This work has changed. Reload it or save a copy.");
        }

        if (previous is not null)
        {
            await EffectDesignStorage.WriteAsync(path + ".bak", previous, documentType, cancellationToken).ConfigureAwait(false);
        }
        var saved = document with { Revision = revision };
        await EffectDesignStorage.WriteAsync(path, saved, documentType, cancellationToken).ConfigureAwait(false);
        return saved;
    }

    private async Task<(ImmutableArray<EffectDesignDocument>, ImmutableArray<Guid>)> ScanAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Directory.Exists(DirectoryPath))
        {
            return ([], []);
        }

        var works = ImmutableArray.CreateBuilder<EffectDesignDocument>();
        var damaged = ImmutableArray.CreateBuilder<Guid>();
        foreach (var path in Directory.EnumerateFiles(DirectoryPath, "work-*.json").Order(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path).AsSpan(5), "N", out var id))
            {
                continue;
            }
            try
            {
                works.Add(await ReadWorkAsync(path, id, cancellationToken).ConfigureAwait(false));
            }
            catch (InvalidDataException)
            {
                damaged.Add(id);
            }
        }
        return (works.ToImmutable(), damaged.ToImmutable());
    }

    private static async Task<EffectDesignDocument> ReadWorkAsync(string path, Guid workId, CancellationToken cancellationToken)
    {
        var document = await EffectDesignStorage.ReadAsync(path, documentType, cancellationToken).ConfigureAwait(false);
        EffectDesignValidation.Validate(document);
        if (document.WorkId != workId || document.Revision == Guid.Empty)
        {
            throw new InvalidDataException("The effect design file does not match its identity.");
        }
        return document;
    }

    private string WorkPath(Guid id) => Path.Combine(DirectoryPath, $"work-{id:N}.json");
}
