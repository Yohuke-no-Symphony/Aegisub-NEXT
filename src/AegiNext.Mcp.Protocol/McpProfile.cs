using System.Security.Cryptography;
using System.Text;

namespace AegiNext.Mcp.Protocol;

public sealed class McpProfile
{
    public const int PIPE_VERSION = 1;

    public McpProfile(string preferencesDirectory)
    {
        PreferencesDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(preferencesDirectory));
        DirectoryPath = Path.Combine(PreferencesDirectory, "mcp");
        var key = OperatingSystem.IsWindows() ? PreferencesDirectory.ToUpperInvariant() : PreferencesDirectory;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Environment.UserName + "\n" + key));
        PipeName = "aegn-mcp-" + Convert.ToHexString(hash.AsSpan(0, 12)).ToLowerInvariant();
    }

    public string PreferencesDirectory { get; }
    public string DirectoryPath { get; }
    public string PipeName { get; }
    public string SettingsPath => Path.Combine(PreferencesDirectory, "mcp-settings.json");
    public string CredentialsPath => Path.Combine(DirectoryPath, "clients.json");
    public string BrokerLockPath => Path.Combine(DirectoryPath, "broker.lock");

    public void EnsurePrivateDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(DirectoryPath);
        }
        else
        {
            Directory.CreateDirectory(DirectoryPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}
