using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace AegiNext.Export.Presets;

/// <summary>Strict, versioned .aegiexports UTF-8 exchange files and individual library atomic storage.</summary>
public static class VideoExportPresetStore
{
    public const int MAXIMUM_FILE_BYTES = 4 * 1024 * 1024;

    private static readonly UTF8Encoding strictUtf8 = new(false, true);
    private static readonly JsonSerializerOptions options = CreateOptions();

    /// <summary>Rendered video export the preset is fully verified; retain corresponding I/O exceptions if the file does not exist.</summary>
    public static async Task<VideoExportPresetCollection> LoadAsync(string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
        if (stream.Length > MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("The rendered video export preset file exceeds 4 MiB.");
        }

        using var buffer = new MemoryStream(checked((int)stream.Length));
        var chunk = new byte[65536];
        var read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
        while (read > 0)
        {
            if (buffer.Length + read > MAXIMUM_FILE_BYTES)
            {
                throw new InvalidDataException("The rendered video export preset file exceeds 4 MiB.");
            }

            buffer.Write(chunk, 0, read);
            read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return Deserialize(buffer.ToArray());
    }

    /// <summary>After verifying the complete set, perform atomic replacement on the target file. If the operation fails before committing, retain the old file and clear the temporary storage.</summary>
    public static async Task SaveAsync(VideoExportPresetCollection collection, string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();
        var bytes = Serialize(collection);
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             65536, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, fullPath, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>After verifying the identity, name, and all parameters, a capacity-limited UTF-8 switch document is generated.</summary>
    public static byte[] Serialize(VideoExportPresetCollection collection)
    {
        VideoExportPresetValidator.Validate(collection);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(collection, options);
        if (bytes.Length > MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("The rendered video export preset file exceeds 4 MiB.");
        }

        return bytes;
    }

    /// <summary>Reject illegal UTF-8, duplicate, unknown, missing fields, integer enumerations, and unsupported versions or parameters.</summary>
    public static VideoExportPresetCollection Deserialize(ReadOnlySpan<byte> json)
    {
        if (json.Length > MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("The rendered video export preset file exceeds 4 MiB.");
        }

        try
        {
            _ = strictUtf8.GetCharCount(json);
            using var document = JsonDocument.Parse(json.ToArray(), new() { MaxDepth = 8 });
            RejectDuplicateKeys(document.RootElement);
            var normalized = Migrate(document.RootElement);
            var collection = normalized.Deserialize<VideoExportPresetCollection>(options) ??
                             throw new JsonException("The rendered video export preset cannot be null.");
            VideoExportPresetValidator.Validate(collection);
            return collection;
        }
        catch (Exception error) when (error is JsonException or ArgumentException or OverflowException)
        {
            throw new InvalidDataException("The rendered video export preset must use valid UTF-8 JSON.", error);
        }
    }

    private static JsonElement Migrate(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var version) ||
            version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number is not (1 or 2))
        {
            return root;
        }

        if (!root.TryGetProperty("presets", out var presets) || presets.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("The collection of old-fashioned rendered video export presets is no longer valid.");
        }

        foreach (var preset in presets.EnumerateArray())
        {
            if (preset.ValueKind != JsonValueKind.Object || !preset.TryGetProperty("settings", out var settings) ||
                settings.ValueKind != JsonValueKind.Object || !settings.TryGetProperty("codec", out var codec) ||
                codec.ValueKind != JsonValueKind.String)
            {
                throw new JsonException("The parameters of the old version of rendered video export preset are invalid.");
            }

            if (number == 1 && (!settings.TryGetProperty("crf", out var crf) ||
                crf.ValueKind != JsonValueKind.Number || !crf.TryGetInt32(out _) || settings.TryGetProperty("quality", out _) ||
                !LegacyChoice(settings, "codec", "Auto", "H264", "Hevc") ||
                !LegacyChoice(settings, "audioMode", "Copy", "Aac", "None") ||
                !LegacyChoice(settings, "rateControlMode", "CRF", "VBR", "CBR")))
            {
                throw new JsonException("The parameters of the old-fashioned rendered video export preset do not meet the requirements of the v1 contract.");
            }
        }

        var migrated = JsonNode.Parse(root.GetRawText())!.AsObject();
        migrated["version"] = VideoExportPresetCollection.CURRENT_VERSION;
        foreach (var preset in migrated["presets"]!.AsArray())
        {
            var settings = preset!["settings"]!.AsObject();
            if (number == 1)
            {
                settings["quality"] = settings["crf"]!.DeepClone();
                settings.Remove("crf");
            }

            if (!settings.ContainsKey("container"))
            {
                var codec = settings["codec"]!.Deserialize<VideoCodec>(options);
                settings["container"] = VideoExportCapabilities.GetDefaultContainer(codec).ToString();
            }
        }

        return JsonSerializer.SerializeToElement(migrated);
    }

    private static bool LegacyChoice(JsonElement settings, string name, params string[] choices) =>
        settings.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
        choices.Contains(value.GetString(), StringComparer.OrdinalIgnoreCase);

    private static JsonSerializerOptions CreateOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (info.Kind == JsonTypeInfoKind.Object &&
                (info.Type == typeof(VideoExportPresetCollection) || info.Type == typeof(VideoExportPreset) ||
                 info.Type == typeof(VideoExportSettings)))
            {
                foreach (var property in info.Properties)
                {
                    property.IsRequired = true;
                }
            }
        });
        var result = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            MaxDepth = 8,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true,
            TypeInfoResolver = resolver
        };
        result.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
        return result;
    }

    private static void RejectDuplicateKeys(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                {
                    throw new JsonException($"Duplicated fields: {property.Name}");
                }

                RejectDuplicateKeys(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                RejectDuplicateKeys(item);
            }
        }
    }
}
