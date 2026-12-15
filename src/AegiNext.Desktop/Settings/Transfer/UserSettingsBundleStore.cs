using System.Collections.Immutable;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using AegiNext.Application.ColorTags;
using AegiNext.Application.Presets;
using AegiNext.Desktop.Layouts;
using AegiNext.Export.Presets;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Settings.Transfer;

internal static class UserSettingsBundleStore
{
    internal const int CURRENT_VERSION = 5;
    internal const int MAXIMUM_FILE_BYTES = 128 * 1024 * 1024;
    private const string MANIFEST_NAME = "manifest.json";
    private const int MAXIMUM_MANIFEST_BYTES = 1024;
    private static readonly UTF8Encoding strictUtf8 = new(false, true);
    private static ImmutableArray<UserSettingsBundleFile> VersionOneFiles { get; } =
    [
        new("preferences.json", WorkbenchPreferencesStore.MAXIMUM_FILE_BYTES),
        new("subtitle-styles.aegistyles", SubtitleStylePresetStore.MAXIMUM_FILE_BYTES),
        new("effect-scripts.json", EffectScriptPresetStore.MAXIMUM_FILE_BYTES),
        new("export-presets.aegiexports", VideoExportPresetStore.MAXIMUM_FILE_BYTES),
        new("layouts.json", WorkspaceLayoutStore.MAXIMUM_FILE_BYTES)
    ];
    private static ImmutableArray<UserSettingsBundleFile> VersionTwoFiles { get; } =
        [.. VersionOneFiles, new("subtitle-color-tags.json", SubtitleColorTagStore.MAXIMUM_FILE_BYTES)];
    private static ImmutableArray<UserSettingsBundleFile> VersionThreeFiles { get; } =
    [
        new("preferences.json", WorkbenchPreferencesStore.MAXIMUM_FILE_BYTES),
        new("export-presets.aegiexports", VideoExportPresetStore.MAXIMUM_FILE_BYTES),
        new("layouts.json", WorkspaceLayoutStore.MAXIMUM_FILE_BYTES),
        new("subtitle-color-tags.json", SubtitleColorTagStore.MAXIMUM_FILE_BYTES)
    ];
    internal static ImmutableArray<UserSettingsBundleFile> Files { get; } =
        [.. VersionThreeFiles, new("mcp-settings.json", McpPreferences.MAXIMUM_FILE_BYTES)];

    internal static ImmutableArray<UserSettingsBundleFile> GetFiles(int version)
    {
        return version switch
        {
            1 => VersionOneFiles,
            2 => VersionTwoFiles,
            3 => VersionThreeFiles,
            4 or CURRENT_VERSION => Files,
            _ => throw new InvalidDataException("The user settings package version is unsupported.")
        };
    }

    internal static byte[] Serialize(UserSettingsBundle bundle, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var files = SerializeFiles(bundle, cancellationToken);
        files["preferences.json"] = WorkspaceSettingsTransfer.ExportPreferences(files["preferences.json"]);
        files["layouts.json"] = WorkspaceSettingsTransfer.ExportLayouts(bundle.Layouts);
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            var version = CURRENT_VERSION;
            WriteEntry(archive, MANIFEST_NAME, JsonSerializer.SerializeToUtf8Bytes(new { version }), cancellationToken);
            foreach (var file in Files.Where(file => files.ContainsKey(file.Name)))
            {
                WriteEntry(archive, file.Name, files[file.Name], cancellationToken);
            }
        }
        if (buffer.Length > MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("The user settings package exceeds 128 MiB.");
        }
        return buffer.ToArray();
    }

    internal static UserSettingsBundle Deserialize(ReadOnlySpan<byte> bytes, CancellationToken cancellationToken = default)
    {
        var content = ReadArchive(bytes, out var version, cancellationToken);
        return DeserializeSettings(content, version, cancellationToken);
    }

    internal static UserSettingsRestorePayload DeserializeForRestore(ReadOnlySpan<byte> bytes,
        CancellationToken cancellationToken = default)
    {
        var content = ReadArchive(bytes, out var version, cancellationToken);
        var settings = DeserializeSettings(content, version, cancellationToken);
        var restored = SerializeFiles(settings, cancellationToken);
        if (version < 3)
        {
            cancellationToken.ThrowIfCancellationRequested();
            restored.Add("subtitle-styles.aegistyles",
                SubtitleStylePresetStore.Serialize(SubtitleStylePresetStore.Deserialize(content["subtitle-styles.aegistyles"])));
            cancellationToken.ThrowIfCancellationRequested();
            restored.Add("effect-scripts.json",
                EffectScriptPresetStore.Serialize(EffectScriptPresetStore.Deserialize(content["effect-scripts.json"])));
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new(settings, GetFiles(version).Where(file => restored.ContainsKey(file.Name)).ToImmutableArray(), restored);
    }

    private static UserSettingsBundle DeserializeSettings(Dictionary<string, byte[]> content, int version,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var preferences = WorkbenchPreferencesStore.Deserialize(content["preferences.json"], allowForeignWorkspace: true);
        cancellationToken.ThrowIfCancellationRequested();
        var exports = VideoExportPresetStore.Deserialize(content["export-presets.aegiexports"]);
        cancellationToken.ThrowIfCancellationRequested();
        var tags = content.TryGetValue("subtitle-color-tags.json", out var bytes) ? SubtitleColorTagStore.Deserialize(bytes) : null;
        cancellationToken.ThrowIfCancellationRequested();
        var layouts = version == CURRENT_VERSION
            ? WorkspaceSettingsTransfer.ReadLayouts(content["layouts.json"])
            : WorkspaceLayoutStore.Deserialize(content["layouts.json"]);
        cancellationToken.ThrowIfCancellationRequested();
        McpPreferences? mcp = null;
        if (content.TryGetValue("mcp-settings.json", out var mcpBytes))
        {
            try
            {
                mcp = McpSettingsFile.Deserialize(mcpBytes);
            }
            catch (Exception error) when (error is McpOperationException or JsonException)
            {
                throw new InvalidDataException("The MCP settings are invalid.", error);
            }
        }
        return new()
        {
            SourceVersion = version,
            Preferences = preferences,
            ExportPresets = exports,
            ColorTags = tags,
            Layouts = layouts,
            Mcp = mcp
        };
    }

    private static Dictionary<string, byte[]> ReadArchive(ReadOnlySpan<byte> bytes, out int version,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (bytes.Length > MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("The user settings package exceeds 128 MiB.");
        }
        try
        {
            using var buffer = new MemoryStream(bytes.ToArray(), false);
            using var archive = new ZipArchive(buffer, ZipArchiveMode.Read);
            if (archive.Entries.Count < VersionThreeFiles.Length || archive.Entries.Count > VersionTwoFiles.Length + 1)
            {
                throw new InvalidDataException("The user settings package must contain a manifest and all settings files for its version.");
            }
            var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
            long expandedBytes = 0;
            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var maximum = entry.FullName == MANIFEST_NAME ? MAXIMUM_MANIFEST_BYTES :
                    VersionTwoFiles.Concat(Files).FirstOrDefault(file => file.Name == entry.FullName)?.MaximumBytes;
                if (maximum is null || !entries.TryAdd(entry.FullName, entry) || entry.Length > maximum.Value)
                {
                    throw new InvalidDataException("The user settings package contains unknown or duplicate files, entries with paths, or files that exceed the size budget.");
                }
                expandedBytes = checked(expandedBytes + entry.Length);
                if (expandedBytes > MAXIMUM_FILE_BYTES)
                {
                    throw new InvalidDataException("The uncompressed contents of the user settings package exceed 128 MiB.");
                }
            }
            version = ReadManifestVersion(ReadEntry(entries[MANIFEST_NAME], MAXIMUM_MANIFEST_BYTES, cancellationToken));
            var expectedFiles = GetFiles(version);
            if (version >= 3 && !entries.ContainsKey("subtitle-color-tags.json"))
            {
                expectedFiles = expectedFiles.Where(file => file.Name != "subtitle-color-tags.json").ToImmutableArray();
            }
            if (version == CURRENT_VERSION && !entries.ContainsKey("mcp-settings.json"))
            {
                expectedFiles = expectedFiles.Where(file => file.Name != "mcp-settings.json").ToImmutableArray();
            }
            if (entries.Count != expectedFiles.Length + 1 || expectedFiles.Any(file => !entries.ContainsKey(file.Name)))
            {
                throw new InvalidDataException("The files in the user settings package do not match its version manifest.");
            }
            return expectedFiles.ToDictionary(file => file.Name,
                file => ReadEntry(entries[file.Name], file.MaximumBytes, cancellationToken), StringComparer.Ordinal);
        }
        catch (Exception error) when (error is ArgumentException or JsonException or OverflowException or
                                     KeyNotFoundException or InvalidOperationException or NotSupportedException)
        {
            throw new InvalidDataException("The user settings package format is invalid.", error);
        }
    }

    internal static async Task<UserSettingsBundle> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var bytes = await UserSettingsTransferFiles.ReadAsync(path, MAXIMUM_FILE_BYTES, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return Deserialize(bytes, cancellationToken);
    }

    internal static Task SaveAsync(UserSettingsBundle bundle, string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();
        return UserSettingsTransferFiles.WriteAtomicAsync(Path.GetFullPath(path), Serialize(bundle, cancellationToken), cancellationToken);
    }

    internal static Dictionary<string, byte[]> SerializeFiles(UserSettingsBundle bundle,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        cancellationToken.ThrowIfCancellationRequested();
        files.Add("preferences.json", WorkbenchPreferencesStore.Serialize(bundle.Preferences, allowForeignWorkspace: true));
        cancellationToken.ThrowIfCancellationRequested();
        files.Add("export-presets.aegiexports", VideoExportPresetStore.Serialize(bundle.ExportPresets));
        cancellationToken.ThrowIfCancellationRequested();
        files.Add("layouts.json", WorkspaceLayoutStore.Serialize(bundle.Layouts));
        cancellationToken.ThrowIfCancellationRequested();
        if (bundle.ColorTags is { } tags)
        {
            files.Add("subtitle-color-tags.json", SubtitleColorTagStore.Serialize(tags));
            cancellationToken.ThrowIfCancellationRequested();
        }
        if (bundle.Mcp is { } mcp)
        {
            files.Add("mcp-settings.json", McpSettingsFile.Serialize(mcp));
            cancellationToken.ThrowIfCancellationRequested();
        }
        return files;
    }

    private static void WriteEntry(ZipArchive archive, string name, ReadOnlySpan<byte> bytes,
        CancellationToken cancellationToken)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        const int CHUNK_SIZE = 65536;
        while (!bytes.IsEmpty)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var length = Math.Min(bytes.Length, CHUNK_SIZE);
            stream.Write(bytes[..length]);
            bytes = bytes[length..];
        }
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry, int maximumBytes, CancellationToken cancellationToken)
    {
        using var stream = entry.Open();
        var bytes = UserSettingsTransferFiles.Read(stream, maximumBytes, cancellationToken);
        if (bytes.LongLength != entry.Length)
        {
            throw new InvalidDataException("A file in the user settings package has a different length than specified in the manifest.");
        }
        return bytes;
    }

    private static int ReadManifestVersion(ReadOnlySpan<byte> bytes)
    {
        _ = strictUtf8.GetCharCount(bytes);
        using var document = JsonDocument.Parse(bytes.ToArray(), new() { MaxDepth = 2 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("The user settings package manifest is invalid.");
        }
        var properties = root.EnumerateObject().ToArray();
        if (properties.Length != 1 || properties[0].Name != "version" ||
            properties[0].Value.ValueKind != JsonValueKind.Number ||
            !properties[0].Value.TryGetInt32(out var version) || version is < 1 or > CURRENT_VERSION)
        {
            throw new InvalidDataException("The user settings package version is unsupported, or its manifest contains unknown or duplicate fields.");
        }
        return version;
    }
}
