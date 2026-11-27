using System.Security.Cryptography;
using System.Text;
using AegiNext.Application.Tasks;

namespace AegiNext.Desktop.Workspace;

internal sealed class ProjectFileLease(string key, FileStream handle) : IDisposable
{
    internal string Key { get; } = key;

    internal static string GetKey(string path) => AegiTaskResource.StoragePath(path).Key;

    internal static string ResolveProjectFilePath(string path)
    {
        var absolutePath = Path.GetFullPath(path);
        var file = new FileInfo(absolutePath);
        return file.Exists && file.ResolveLinkTarget(true) is { } target ? target.FullName : absolutePath;
    }

    internal static ProjectFileLease? TryAcquire(string preferencesDirectory, string path)
    {
        var key = GetKey(path);
        var directory = Path.Combine(preferencesDirectory, "project-locks");
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var fileName = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        var lockPath = Path.Combine(directory, fileName + ".lock");
        try
        {
            return new(key, new(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
        }
        catch (IOException) when (File.Exists(lockPath))
        {
            return null;
        }
    }

    public void Dispose() => handle.Dispose();
}
