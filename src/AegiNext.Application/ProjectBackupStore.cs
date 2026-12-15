using System.Globalization;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

/// <summary>Save the original snapshot of the project, and trim the number of backups only according to the strict timestamp of the current project.</summary>
public static class ProjectBackupStore
{
    private const string TIMESTAMP_FORMAT = "yyyyMMdd-HHmmssfff";
    private const int TIMESTAMP_LENGTH = 18;
    private const string PROJECT_EXTENSION = ".aeginext";

    /// <summary>Commit the original snapshot backup without overwriting it. The time collision is postponed by milliseconds, and the trimming only occurs after the disk writing is successful.</summary>
    public static Task<string> WriteAsync(ProjectDocument snapshot, string projectPath,
        DateTimeOffset timestamp, int maxCount, CancellationToken cancellationToken = default)
    {
        return WriteCoreAsync(snapshot, projectPath, timestamp, maxCount, null, cancellationToken);
    }

    /// <summary>Call the atomic commit boundary before committing the complete backup. After committing, the backup trimming must be completed.</summary>
    public static Task<string> WriteAsync(ProjectDocument snapshot, string projectPath,
        DateTimeOffset timestamp, int maxCount, Action beforeCommit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(beforeCommit);
        return WriteCoreAsync(snapshot, projectPath, timestamp, maxCount, beforeCommit, cancellationToken);
    }

    private static async Task<string> WriteCoreAsync(ProjectDocument snapshot, string projectPath,
        DateTimeOffset timestamp, int maxCount, Action? beforeCommit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCount, 1);
        cancellationToken.ThrowIfCancellationRequested();
        ProjectValidator.Validate(snapshot);
        var fullPath = GetProjectPath(projectPath);
        var directory = GetBackupDirectory(fullPath);
        Directory.CreateDirectory(directory);
        RejectLinkedDirectory(directory);
        var stem = Path.GetFileNameWithoutExtension(fullPath);
        var local = timestamp.ToLocalTime();
        string backup;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            backup = Path.Combine(directory, stem + "-" + local.ToString(TIMESTAMP_FORMAT, CultureInfo.InvariantCulture) +
                PROJECT_EXTENSION);
            try
            {
                if (beforeCommit is null)
                {
                    await ProjectStore.CreateAsync(snapshot, backup, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await ProjectStore.CreateAsync(snapshot, backup, beforeCommit, cancellationToken).ConfigureAwait(false);
                }
                break;
            }
            catch (IOException) when (File.Exists(backup))
            {
                local = local.AddMilliseconds(1);
            }
        }

        try
        {
            await PruneAsync(fullPath, maxCount, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new ProjectBackupPruneException(backup, error);
        }
        return backup;
    }

    /// <summary>Delete the oldest backups of the current project that have exceeded the maximum number allowed; ignore other files and resource directories.</summary>
    public static Task PruneAsync(string projectPath, int maxCount, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCount, 1);
        cancellationToken.ThrowIfCancellationRequested();
        var fullPath = GetProjectPath(projectPath);
        var directory = GetBackupDirectory(fullPath);
        if (!Directory.Exists(directory))
        {
            return Task.CompletedTask;
        }

        RejectLinkedDirectory(directory);
        var stem = Path.GetFileNameWithoutExtension(fullPath);
        var files = Directory.EnumerateFiles(directory)
            .Where(path => TryReadTimestamp(Path.GetFileName(path), stem, out _))
            .OrderByDescending(Path.GetFileName, StringComparer.Ordinal)
            .Skip(maxCount)
            .ToArray();
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            File.Delete(file);
        }
        return Task.CompletedTask;
    }

    /// <summary>Identify project backups in the backup directory that are named with valid timestamps. Do not access the file contents.</summary>
    public static bool IsBackupPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            var fullPath = Path.GetFullPath(path);
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.Equals(Path.GetFileName(directory), "backup", OperatingSystem.IsWindows()
                    ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                return false;
            }

            var name = Path.GetFileName(fullPath);
            var suffixLength = TIMESTAMP_LENGTH + PROJECT_EXTENSION.Length + 1;
            return name.Length > suffixLength &&
                TryReadTimestamp(name, name[..^suffixLength], out _);
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static bool TryReadTimestamp(string fileName, string stem, out DateTime timestamp)
    {
        var prefix = stem + "-";
        timestamp = default;
        if (fileName.Length != prefix.Length + TIMESTAMP_LENGTH + PROJECT_EXTENSION.Length ||
            !fileName.StartsWith(prefix, StringComparison.Ordinal) ||
            !fileName.EndsWith(PROJECT_EXTENSION, StringComparison.Ordinal))
        {
            return false;
        }

        return DateTime.TryParseExact(fileName.AsSpan(prefix.Length, TIMESTAMP_LENGTH), TIMESTAMP_FORMAT,
            CultureInfo.InvariantCulture, DateTimeStyles.None, out timestamp);
    }

    private static string GetProjectPath(string projectPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);
        var fullPath = Path.GetFullPath(projectPath);
        if (string.IsNullOrEmpty(Path.GetFileNameWithoutExtension(fullPath)))
        {
            throw new ArgumentException("The project file must have a name.", nameof(projectPath));
        }
        return fullPath;
    }

    private static string GetBackupDirectory(string projectPath) =>
        Path.Combine(Path.GetDirectoryName(projectPath)!, "backup");

    private static void RejectLinkedDirectory(string directory)
    {
        if (new DirectoryInfo(directory).LinkTarget is not null)
        {
            throw new InvalidDataException("The backup directory cannot be a symbolic link.");
        }
    }
}
