using System.Text.Json;

namespace AegiNext.Mcp.Protocol;

public static class McpSettingsFile
{
    public static async Task<McpPreferences> ReadAsync(McpProfile profile, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(profile.SettingsPath))
        {
            return new();
        }
        if (new FileInfo(profile.SettingsPath).Length > McpPreferences.MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("MCP settings are too large.");
        }
        return Deserialize(await File.ReadAllBytesAsync(profile.SettingsPath, cancellationToken).ConfigureAwait(false));
    }

    public static McpPreferences Deserialize(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > McpPreferences.MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("MCP settings are too large.");
        }
        var preferences = JsonSerializer.Deserialize<McpPreferences>(bytes, McpJson.Options)
            ?? throw new InvalidDataException("MCP settings are empty.");
        preferences.Validate();
        return preferences;
    }

    public static byte[] Serialize(McpPreferences preferences)
    {
        preferences.Validate();
        return JsonSerializer.SerializeToUtf8Bytes(preferences, McpJson.Options);
    }

    public static Task WriteAsync(McpProfile profile, McpPreferences preferences, CancellationToken cancellationToken = default) =>
        WritePrivateFileAsync(profile.SettingsPath, Serialize(preferences), cancellationToken);

    public static async Task WritePrivateFileAsync(string destination, byte[] bytes, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions
            {
                Access = FileAccess.Write,
                Mode = FileMode.CreateNew,
                Options = FileOptions.Asynchronous | FileOptions.WriteThrough
            };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }
            await using (var stream = new FileStream(temporary, options))
            {
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
