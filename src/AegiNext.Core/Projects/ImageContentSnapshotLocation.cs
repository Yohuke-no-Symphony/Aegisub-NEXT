namespace AegiNext.Core.Projects;

/// <summary>Compress the temporary version of the image by using the fingerprint of the accepted content; this does not change the hosting or external link identity of the project.</summary>
public static class ImageContentSnapshotLocation
{
    /// <summary>Obtain a temporary cache directory that can be read by both the preview and independent export processes.</summary>
    public static string DirectoryPath => Path.Combine(Path.GetTempPath(), "AegiNext", "image-content");

    /// <summary>Obtain the immutable cache path for the specified SHA-256 version.</summary>
    public static string Resolve(string sha256)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256);
        if (sha256.Length != 64 || !sha256.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException("The image version must be a SHA-256 fingerprint.", nameof(sha256));
        }
        return Path.Combine(DirectoryPath, sha256.ToLowerInvariant());
    }
}
