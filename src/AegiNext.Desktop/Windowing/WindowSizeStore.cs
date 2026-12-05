using System.Diagnostics;
using System.Text.Json;

namespace AegiNext.Desktop.Windowing;

internal sealed class WindowSizeStore(string preferencesDirectory)
{
    private const int MAXIMUM_FILE_BYTES = 1024;
    private readonly string directory = Path.Combine(preferencesDirectory, "window-sizes");

    internal SavedWindowSize? Read(string key)
    {
        var path = GetPath(key);
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > MAXIMUM_FILE_BYTES)
            {
                return null;
            }
            var size = JsonSerializer.Deserialize<SavedWindowSize>(stream);
            return size is { IsValid: true } ? size : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceWarning("Could not read window size for {0}: {1}", key, error.Message);
            return null;
        }
    }

    internal void Save(string key, SavedWindowSize size)
    {
        if (!size.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(size));
        }
        var path = GetPath(key);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            try
            {
                File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(size));
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not save window size for {0}: {1}", key, error.Message);
        }
    }

    private string GetPath(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (!key.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_'))
        {
            throw new ArgumentException("Window size keys must be portable file names.", nameof(key));
        }
        return Path.Combine(directory, key + ".json");
    }
}
