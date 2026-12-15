namespace AegiNext.Desktop.Diagnostics;

internal static class WorkspaceProbeProfile
{
    private static readonly string[] sourceFiles = ["preferences.json", "subtitle-styles.aegistyles"];

    internal static void Prepare(WorkspaceProbeOptions options)
    {
        if (Directory.Exists(options.ProfileDirectory))
        {
            throw new InvalidOperationException("The diagnostic directory must be an independent directory that has not yet been created.");
        }
        if (options.SourceProfileDirectory is { } sourceDirectory && !Directory.Exists(sourceDirectory))
        {
            throw new DirectoryNotFoundException("The source directory for the probe does not exist.");
        }

        Directory.CreateDirectory(options.ProfileDirectory);
        if (options.SourceProfileDirectory is not { } source)
        {
            return;
        }
        foreach (var name in sourceFiles)
        {
            var path = Path.Combine(source, name);
            if (File.Exists(path))
            {
                File.Copy(path, Path.Combine(options.ProfileDirectory, name));
            }
        }
        var effectLibrary = Path.Combine(source, "effect-library");
        if (Directory.Exists(effectLibrary))
        {
            CopyLibrary(effectLibrary, Path.Combine(options.ProfileDirectory, "effect-library"));
        }
    }

    private static void CopyLibrary(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        }
        foreach (var directory in Directory.EnumerateDirectories(source))
        {
            if (new DirectoryInfo(directory).LinkTarget is not null)
            {
                throw new InvalidDataException("The effect library diagnostic copies cannot contain directory links.");
            }
            CopyLibrary(directory, Path.Combine(destination, Path.GetFileName(directory)));
        }
    }
}
