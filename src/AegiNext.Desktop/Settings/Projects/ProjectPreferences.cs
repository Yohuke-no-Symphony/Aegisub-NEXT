namespace AegiNext.Desktop.Settings.Projects;

/// <summary>The default position of the project, material import, independent automatic saving, and historical backup strategies.</summary>
public sealed record ProjectPreferences
{
    public string WorkspaceRoot { get; init; } = ResolveDefaultWorkspaceRoot(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Path.GetTempPath());
    public bool AutoSaveEnabled { get; init; } = true;
    public int AutoSaveIntervalMinutes { get; init; } = 2;
    public bool BackupEnabled { get; init; } = true;
    public int BackupIntervalMinutes { get; init; } = 5;
    public int MaximumBackupCount { get; init; } = 20;
    public bool CopyImportedAssetsToSources { get; init; } = true;

    internal static string ResolveDefaultWorkspaceRoot(string documents, string profile, string temporary)
    {
        var root = Path.IsPathFullyQualified(documents) ? documents :
            Path.IsPathFullyQualified(profile) ? profile : temporary;
        return Path.Combine(root, "AegiNext", "Workspace");
    }

    /// <summary>Verified the path syntax and protection policies. No directories were created, or checked for writable status.</summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(WorkspaceRoot) || !Path.IsPathFullyQualified(WorkspaceRoot) ||
            WorkspaceRoot.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ||
            AutoSaveIntervalMinutes is < 1 or > 1440 || BackupIntervalMinutes is < 1 or > 1440 ||
            MaximumBackupCount is < 1 or > 1000)
        {
            throw new InvalidDataException("The project settings contain invalid workspace paths, time intervals, or backup quantities.");
        }

        try
        {
            _ = Path.GetFullPath(WorkspaceRoot);
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new InvalidDataException("The path to the project workspace is invalid.", error);
        }
    }
}
