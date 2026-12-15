namespace AegiNext.Application;

/// <summary>The backup has been committed, but subsequent trimming attempts failed.</summary>
public sealed class ProjectBackupPruneException : IOException
{
    /// <summary>Created a trim error with the committed backup path.</summary>
    public ProjectBackupPruneException(string backupPath, Exception innerException)
        : base("The project backup has been saved, but the attempt to delete the old backups failed.", innerException)
    {
        BackupPath = backupPath;
    }

    public string BackupPath { get; }
}
