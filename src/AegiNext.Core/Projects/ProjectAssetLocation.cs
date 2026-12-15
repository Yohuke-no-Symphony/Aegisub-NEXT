namespace AegiNext.Core.Projects;

/// <summary>Unify the interpretation of project resources; relative paths should not deviate from the project directory, so that external media can be re-bound on different machines.</summary>
public static class ProjectAssetLocation
{
    /// <summary>The project directory is used to parse the input path, and both relative and absolute path separators are supported. It prevents the misinterpretation of absolute references from different platforms as relative paths.</summary>
    public static string ResolveInputPath(string path, string projectDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectDirectory);
        if (IsAbsoluteReference(path) && !Path.IsPathFullyQualified(path))
        {
            throw new NotSupportedException("The external media path belongs to another platform; relink the media.");
        }

        if (!Path.IsPathFullyQualified(path))
        {
            path = path.Replace('\\', Path.DirectorySeparatorChar);
        }

        return Path.GetFullPath(path, Path.GetFullPath(projectDirectory));
    }

    /// <summary>Attempting to generate the relative path within the project. Returns false for paths outside the project or those that cannot be represented across platforms.</summary>
    public static bool TryGetRelativePath(string path, string projectDirectory, out string relativePath)
    {
        var source = ResolveInputPath(path, projectDirectory);
        var relative = Path.GetRelativePath(Path.GetFullPath(projectDirectory), source)
            .Replace(Path.DirectorySeparatorChar, '/');
        try
        {
            ProjectValidator.ValidateRelativePath(relative);
            relativePath = relative;
            return true;
        }
        catch (InvalidDataException)
        {
            relativePath = string.Empty;
            return false;
        }
    }

    /// <summary>Parsing the paths that can be used on this machine; absolute paths on different platforms are retained within the project, but cannot be resolved on the current platform.</summary>
    public static string Resolve(ProjectAsset asset, string projectDirectory)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectDirectory);
        if (asset.ExternalPath is { } external)
        {
            if (!(asset.Kind == ProjectAssetKind.MEDIA || asset.Kind == ProjectAssetKind.IMAGE && asset.Storage == ProjectAssetStorage.LINKED) ||
                asset.RelativePath != string.Empty || !IsAbsoluteReference(external))
            {
                throw new InvalidDataException("Invalid external asset reference.");
            }

            if (!Path.IsPathFullyQualified(external))
            {
                throw new NotSupportedException("The external asset path belongs to another platform; relocate the asset.");
            }

            return Path.GetFullPath(external);
        }

        ProjectValidator.ValidateRelativePath(asset.RelativePath);
        return Path.GetFullPath(Path.Combine(projectDirectory, asset.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
    }

    /// <summary>Recognize Unix and Windows drive letters, using UNC as an absolute reference. Do not access the file system.</summary>
    public static bool IsAbsoluteReference(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 32768 || value.Any(char.IsControl))
        {
            return false;
        }

        return value.StartsWith('/') || value.StartsWith("\\\\", StringComparison.Ordinal) ||
            value.Length >= 3 && char.IsAsciiLetter(value[0]) && value[1] == ':' && value[2] is '/' or '\\';
    }
}
