using System.Security.Cryptography;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Settings.Mcp;

internal static class McpHarnessSkillInstaller
{
    internal const string SKILL_NAME = "aeginext-mcp";
    internal const string RESOURCE_NAME = "AegiNext.Desktop.Automation.Skills." + SKILL_NAME + ".SKILL.md";
    internal const string PATH_CONFLICT = "skill_path_conflict";
    internal const string TARGET_CHANGED = "skill_target_changed";
    internal const string RESOURCE_MISSING = "skill_resource_missing";
    private const string LEASE_NAME = "AegiNext.Mcp.SkillInstallation";
    private static readonly Lazy<(byte[] Bytes, string Hash)> bundledSkill = new(ReadBundledSkill);

    internal static McpHarnessSkillState ReadState(string skillDirectory)
    {
        try
        {
            var (directory, target) = GetPaths(skillDirectory);
            var currentHash = ReadHash(directory, target);
            if (currentHash is null)
            {
                return McpHarnessSkillState.NOT_INSTALLED;
            }

            return currentHash == bundledSkill.Value.Hash ? McpHarnessSkillState.INSTALLED : McpHarnessSkillState.UPDATE_AVAILABLE;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or McpOperationException)
        {
            return McpHarnessSkillState.UNKNOWN;
        }
    }

    internal static async Task<McpHarnessSkillInstallResult> InstallAsync(string skillDirectory,
        Func<string, CancellationToken, Task<bool>>? confirmReplacement, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (directory, target) = GetPaths(skillDirectory);
        var (bundled, bundledHash) = bundledSkill.Value;
        var previousHash = await Task.Run(() => ReadHash(directory, target), cancellationToken);
        if (previousHash == bundledHash)
        {
            return McpHarnessSkillInstallResult.ALREADY_INSTALLED;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (previousHash is not null && (confirmReplacement is null || !await confirmReplacement(target, cancellationToken)))
        {
            return McpHarnessSkillInstallResult.CANCELLED;
        }

        return await Task.Run(() => Commit(directory, target, bundled, bundledHash, previousHash, cancellationToken), cancellationToken);
    }

    private static (string Directory, string Target) GetPaths(string skillDirectory)
    {
        if (!Path.IsPathFullyQualified(skillDirectory))
        {
            throw new McpOperationException(PATH_CONFLICT, skillDirectory);
        }

        var directory = Path.Combine(Path.GetFullPath(skillDirectory), SKILL_NAME);
        return (directory, Path.Combine(directory, "SKILL.md"));
    }

    private static (byte[] Bytes, string Hash) ReadBundledSkill()
    {
        using var resource = typeof(McpHarnessSkillInstaller).Assembly.GetManifestResourceStream(RESOURCE_NAME)
            ?? throw new McpOperationException(RESOURCE_MISSING, SKILL_NAME);
        using var buffer = new MemoryStream();
        resource.CopyTo(buffer);
        var bytes = buffer.ToArray();
        return (bytes, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    private static McpHarnessSkillInstallResult Commit(string directory, string target, byte[] bundled, string bundledHash,
        string? previousHash, CancellationToken cancellationToken)
    {
        using var lease = new Mutex(false, LEASE_NAME, new NamedWaitHandleOptions
        {
            CurrentUserOnly = true,
            CurrentSessionOnly = false
        }, out _);
        AcquireLease(lease, cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var currentHash = ReadHash(directory, target);
            if (previousHash is null && currentHash == bundledHash)
            {
                return McpHarnessSkillInstallResult.ALREADY_INSTALLED;
            }
            if (currentHash != previousHash)
            {
                throw new McpOperationException(TARGET_CHANGED, target);
            }

            Directory.CreateDirectory(directory);
            var temporary = Path.Combine(directory, $".SKILL.{Guid.NewGuid():N}.tmp");
            try
            {
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Write(bundled);
                    output.Flush(flushToDisk: true);
                }
                if (ReadHash(directory, target) != previousHash)
                {
                    throw new McpOperationException(TARGET_CHANGED, target);
                }
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temporary, target, overwrite: previousHash is not null);
                return McpHarnessSkillInstallResult.INSTALLED;
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        finally
        {
            lease.ReleaseMutex();
        }
    }

    private static void AcquireLease(Mutex lease, CancellationToken cancellationToken)
    {
        try
        {
            while (!lease.WaitOne(100))
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
        catch (AbandonedMutexException)
        {
            // WaitOne grants ownership when the previous installer exits while holding the mutex.
        }
    }

    private static string? ReadHash(string directory, string target)
    {
        try
        {
            RequireEntry(directory, directoryExpected: true);
            RequireEntry(target, directoryExpected: false);
            using var input = File.OpenRead(target);
            return Convert.ToHexString(SHA256.HashData(input));
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static void RequireEntry(string path, bool directoryExpected)
    {
        var attributes = File.GetAttributes(path);
        if (attributes.HasFlag(FileAttributes.ReparsePoint) || attributes.HasFlag(FileAttributes.Directory) != directoryExpected)
        {
            throw new McpOperationException(PATH_CONFLICT, path);
        }
    }
}
