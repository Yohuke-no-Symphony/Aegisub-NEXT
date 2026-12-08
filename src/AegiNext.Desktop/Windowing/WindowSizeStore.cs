using System.Diagnostics;
using System.Text.Json;
using AegiNext.Desktop.Settings;
using AegiNext.Application.Workspace;

namespace AegiNext.Desktop.Windowing;

internal sealed class WindowSizeStore(string preferencesDirectory)
{
    private const int MAXIMUM_LEGACY_FILE_BYTES = 1024;
    private readonly string legacyDirectory = Path.Combine(preferencesDirectory, "window-sizes");
    private readonly WorkspaceStateStore<DesktopGlobalWorkspaceState> store = DesktopGlobalWorkspaceState.Open(preferencesDirectory);

    internal SavedWindowSize? Read(string key)
    {
        ValidateKey(key);
        try
        {
            var state = store.ReadAsync().GetAwaiter().GetResult();
            if (state?.WindowSizes?.GetValueOrDefault(key) is { IsValid: true } remembered)
            {
                return remembered;
            }

            var legacy = ReadLegacy(key);
            if (legacy is not null)
            {
                Save(key, legacy);
            }
            return legacy;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            Trace.TraceWarning("Could not read window size for {0}: {1}", key, error.Message);
            return null;
        }
    }

    internal void Save(string key, SavedWindowSize size)
    {
        ValidateKey(key);
        if (!size.IsValid)
        {
            throw new ArgumentOutOfRangeException(nameof(size));
        }
        try
        {
            store.UpdateAsync(state =>
            {
                var sizes = new Dictionary<string, SavedWindowSize>(state.WindowSizes ?? new(), StringComparer.Ordinal)
                {
                    [key] = size
                };
                return state with { WindowSizes = sizes };
            }).GetAwaiter().GetResult();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            Trace.TraceWarning("Could not save window size for {0}: {1}", key, error.Message);
        }
    }

    private SavedWindowSize? ReadLegacy(string key)
    {
        var path = Path.Combine(legacyDirectory, key + ".json");
        if (!File.Exists(path))
        {
            return null;
        }
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length > MAXIMUM_LEGACY_FILE_BYTES)
        {
            return null;
        }
        return JsonSerializer.Deserialize<SavedWindowSize>(stream) is { IsValid: true } size ? size : null;
    }

    private static void ValidateKey(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (!key.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_'))
        {
            throw new ArgumentException("Window size keys must be portable file names.", nameof(key));
        }
    }
}
