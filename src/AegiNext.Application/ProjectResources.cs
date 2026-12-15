using System.Collections.Immutable;
using System.Security.Cryptography;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

/// <summary>Resource import and saving are re-located; media is selected for relative or external references according to the project directory. Fonts and images are placed in the resource directory.</summary>
public static class ProjectResources
{
    /// <summary>Parse the source path using the project directory, import media references, or copy fonts/pictures. The target content is named using a hash.</summary>
    public static async Task<ProjectAsset> ImportAsync(string sourcePath, ProjectAssetKind kind, string projectDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectDirectory);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var source = ProjectAssetLocation.ResolveInputPath(sourcePath, projectDirectory);
        if (!File.Exists(source))
        {
            throw new FileNotFoundException("The resource does not exist.", source);
        }

        if (kind == ProjectAssetKind.MEDIA)
        {
            return RelocateMedia(new(Guid.NewGuid(), kind, string.Empty), source, projectDirectory);
        }

        var directory = Path.Combine(Path.GetFullPath(projectDirectory), "assets");
        Directory.CreateDirectory(directory);
        if (new DirectoryInfo(directory).LinkTarget is not null)
        {
            throw new InvalidDataException("Resource directories cannot be symbolic links.");
        }

        var temporary = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
        try
        {
            byte[] hash;
            await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true))
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, true))
            {
                if (input.Length > 256L * 1024 * 1024)
                {
                    throw new InvalidDataException("The font or image resources exceed 256 MiB.");
                }

                var buffer = new byte[65536];
                long total = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > 256L * 1024 * 1024)
                    {
                        throw new InvalidDataException("The font or image resources exceed 256 MiB.");
                    }

                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                output.Position = 0;
                hash = await SHA256.HashDataAsync(output, cancellationToken).ConfigureAwait(false);
                output.Flush(true);
            }

            var digest = Convert.ToHexStringLower(hash);
            var extension = Path.GetExtension(source).ToLowerInvariant();
            if (extension.Length > 16 || extension.Any(character => character != '.' && !char.IsAsciiLetterOrDigit(character)))
            {
                extension = ".bin";
            }

            var relative = $"assets/{digest}{extension}";
            var destination = Path.Combine(directory, digest + extension);
            cancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(destination))
            {
                if (new FileInfo(destination).LinkTarget is not null)
                {
                    throw new InvalidDataException("Resource files cannot be symbolic links.");
                }

                await using var existing = File.OpenRead(destination);
                var existingHash = await SHA256.HashDataAsync(existing, cancellationToken).ConfigureAwait(false);
                if (!CryptographicOperations.FixedTimeEquals(hash, existingHash))
                {
                    throw new InvalidDataException("There are already project resources with the same name but different contents.");
                }
            }
            else
            {
                File.Move(temporary, destination);
            }

            return new(Guid.NewGuid(), kind, relative, digest);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Standardize the media references within the project directory; do not access the file system, and retain the original snapshot in case of no changes.</summary>
    public static ProjectDocument NormalizeMediaReferences(ProjectDocument document, string projectDirectory)
    {
        ProjectValidator.Validate(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectDirectory);
        ImmutableArray<ProjectAsset>.Builder? assets = null;
        for (var index = 0; index < document.Assets.Length; index++)
        {
            var asset = document.Assets[index];
            if (!IsLinkedResource(asset))
            {
                continue;
            }

            var normalized = RebaseMedia(asset, projectDirectory, projectDirectory);
            if (normalized != asset)
            {
                assets ??= document.Assets.ToBuilder();
                assets[index] = normalized;
            }
        }

        if (assets is null)
        {
            return document;
        }

        var result = document with { Assets = assets.ToImmutable() };
        ProjectValidator.Validate(result);
        return result;
    }

    /// <summary>To save the copied managed resources as a new file, relocate the media references to the new project directory. The original project and old resources remain unchanged.</summary>
    public static async Task<ProjectDocument> RebaseAsync(ProjectDocument document, string oldDirectory, string newDirectory,
        CancellationToken cancellationToken = default)
    {
        await using var prepared = await PrepareRebaseAsync(document, oldDirectory, newDirectory, cancellationToken).ConfigureAwait(false);
        await prepared.CommitAsync(cancellationToken).ConfigureAwait(false);
        prepared.Accept();
        return prepared.Snapshot;
    }

    /// <summary>The entire batch is temporarily saved as required resources. The target directory remains unchanged before release, and after the project is successfully saved, it will be accepted by the caller.</summary>
    public static async Task<PreparedProjectRelocation> PrepareRebaseAsync(ProjectDocument document, string oldDirectory,
        string newDirectory, CancellationToken cancellationToken = default)
    {
        ProjectValidator.Validate(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(oldDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(newDirectory);
        cancellationToken.ThrowIfCancellationRequested();
        var destination = Path.GetFullPath(newDirectory);
        var staging = Path.Combine(Path.GetTempPath(), $"aeginext-rebase-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            var assets = ImmutableArray.CreateBuilder<ProjectAsset>(document.Assets.Length);
            var resources = new Dictionary<string, ProjectMergeResourceFile>(StringComparer.Ordinal);
            var reserved = document.Assets.Select(asset => asset.RelativePath.Split('/')[0]).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var importFolder = Guid.NewGuid().ToString("N");
            while (reserved.Contains(importFolder))
            {
                importFolder = Guid.NewGuid().ToString("N");
            }
            var importDirectory = Path.Combine(staging, importFolder);
            foreach (var asset in document.Assets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (IsLinkedResource(asset))
                {
                    assets.Add(RebaseMedia(asset, oldDirectory, destination));
                    continue;
                }
                var source = ProjectAssetLocation.Resolve(asset, oldDirectory);
                var imported = await ImportAsync(source, asset.Kind, importDirectory, cancellationToken).ConfigureAwait(false);
                if (asset.Sha256 is { } expected && !string.Equals(expected, imported.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("The resource content does not match the SHA-256 recorded in the project files.");
                }
                var staged = ProjectAssetLocation.Resolve(imported, importDirectory);
                var retained = Path.Combine(staging, asset.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                if (!string.Equals(staged, retained, StringComparison.Ordinal))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(retained)!);
                    File.Copy(staged, retained, true);
                }
                var resource = new ProjectMergeResourceFile(asset.RelativePath, imported.Sha256!);
                if (resources.TryGetValue(asset.RelativePath, out var previous) && previous.Sha256 != resource.Sha256)
                {
                    throw new InvalidDataException("The same managed resource path can correspond to different contents.");
                }
                resources[asset.RelativePath] = resource;
                assets.Add(asset with { Sha256 = imported.Sha256 });
            }
            var snapshot = document with { Assets = assets.ToImmutable() };
            ProjectValidator.Validate(snapshot);
            cancellationToken.ThrowIfCancellationRequested();
            return new(snapshot, new(resources.Values.ToArray(), destination, staging));
        }
        catch (Exception error)
        {
            try
            {
                Directory.Delete(staging, true);
            }
            catch (Exception cleanupError)
            {
                throw new AggregateException("Failed to prepare the relocation resources. An error occurred while cleaning the temporary files.", error, cleanupError);
            }
            throw;
        }
    }

    private static bool IsLinkedResource(ProjectAsset asset) => asset.Kind == ProjectAssetKind.MEDIA ||
        asset.Kind == ProjectAssetKind.IMAGE && asset.Storage == ProjectAssetStorage.LINKED;

    internal static ProjectAsset RebaseMedia(ProjectAsset asset, string oldDirectory, string newDirectory)
    {
        if (asset.ExternalPath is { } external && !Path.IsPathFullyQualified(external))
        {
            return asset;
        }

        return RelocateMedia(asset, ProjectAssetLocation.Resolve(asset, oldDirectory), newDirectory);
    }

    private static ProjectAsset RelocateMedia(ProjectAsset asset, string source, string projectDirectory)
    {
        return ProjectAssetLocation.TryGetRelativePath(source, projectDirectory, out var relativePath)
            ? asset with { RelativePath = relativePath, ExternalPath = null }
            : asset with { RelativePath = string.Empty, ExternalPath = source };
    }
}
