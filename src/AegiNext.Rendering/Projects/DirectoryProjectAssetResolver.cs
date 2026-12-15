using System.Security.Cryptography;
using AegiNext.Core.Projects;

namespace AegiNext.Rendering.Projects;

/// <summary>Parse resources from the explicit project directory and validate the optional SHA-256.</summary>
public sealed class DirectoryProjectAssetResolver : IProjectAssetResolver
{
    private readonly string projectDirectory;

    /// <summary>Bind the project directory.</summary>
    public DirectoryProjectAssetResolver(string projectDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectDirectory);
        this.projectDirectory = Path.GetFullPath(projectDirectory);
    }

    /// <inheritdoc />
    public Stream Open(ProjectAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        string? path = null;
        if (asset.Kind == ProjectAssetKind.IMAGE && asset.Sha256 is { } version)
        {
            var cached = ImageContentSnapshotLocation.Resolve(version);
            if (File.Exists(cached))
            {
                path = cached;
            }
        }
        path ??= ProjectAssetLocation.Resolve(asset, projectDirectory);
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (stream.Length > 256 * 1024 * 1024)
            {
                throw new InvalidDataException("The font or image asset exceeds 256 MiB.");
            }

            if (asset.Sha256 is { } expected && !Convert.ToHexString(SHA256.HashData(stream)).Equals(expected, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("The project asset SHA-256 verification failed.");
            }

            stream.Position = 0;
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }
}
