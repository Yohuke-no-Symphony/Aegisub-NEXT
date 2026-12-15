using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using AegiNext.Core.Presets;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Application.Presets;

/// <summary>Only used for the strict UTF-8 metadata storage of local style entries in this version.</summary>
public static class SubtitleStylePresetMetadataStore
{
    [SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "Project constants use ALL_UPPER.")]
    public const int MAXIMUM_FILE_BYTES = 16 * 1024 * 1024;
    private static readonly UTF8Encoding strictUtf8 = new(false, true);
    private static readonly JsonSerializerOptions options = CreateOptions();
    private static readonly JsonTypeInfo<SubtitleStylePresetCollection> typeInfo = (JsonTypeInfo<SubtitleStylePresetCollection>)options.GetTypeInfo(typeof(SubtitleStylePresetCollection));

    /// <summary>Read and verify the swap file. If the file does not exist, an appropriate I/O exception will be thrown.</summary>
    public static async Task<SubtitleStylePresetCollection> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var bytes = await PresetFileReader.ReadAsync(path, MAXIMUM_FILE_BYTES, cancellationToken).ConfigureAwait(false);
        return Deserialize(bytes);
    }

    /// <summary>After verifying the complete collection, the target file is replaced atomically. If the operation fails before committing, the old file will be retained.</summary>
    public static Task SaveAsync(SubtitleStylePresetCollection collection, string path, CancellationToken cancellationToken = default)
    {
        return SaveAsync(collection, path, null, cancellationToken);
    }

    /// <summary>Prepares an atomic replacement, invoking the commit boundary only after the temporary file is flushed.</summary>
    public static async Task SaveAsync(SubtitleStylePresetCollection collection, string path, Action? beforeCommit,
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
            beforeCommit?.Invoke();
            File.Move(temporary, fullPath, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Generates the current version of UTF-8 metadata, which contains no font bytes.</summary>
    public static byte[] Serialize(SubtitleStylePresetCollection collection)
    {
        SubtitleStylePresetValidator.Validate(collection);
        var result = JsonSerializer.SerializeToUtf8Bytes(collection, typeInfo);
        if (result.Length > MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("The preset file exceeds 16 MiB.");
        }

        return result;
    }

    /// <summary>Reject old versions, invalid UTF-8 formats, as well as duplicate, unknown, or missing metadata fields.</summary>
    public static SubtitleStylePresetCollection Deserialize(ReadOnlySpan<byte> json)
    {
        if (json.Length > MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("The preset file exceeds 16 MiB.");
        }

        try
        {
            _ = strictUtf8.GetCharCount(json);
            using var parsed = JsonDocument.Parse(json.ToArray(), new() { MaxDepth = 16 });
            RejectDuplicateKeys(parsed.RootElement);
            if (!parsed.RootElement.TryGetProperty("version", out var version) || !version.TryGetInt32(out var number) ||
                number != SubtitleStylePresetCollection.CURRENT_VERSION)
            {
                throw new JsonException("It does not support older style libraries. Please export them using the current version.");
            }
            var content = parsed.RootElement;
            var collection = content.Deserialize(typeInfo) ??
                throw new JsonException("The style library cannot be set to null.");
            SubtitleStylePresetValidator.Validate(collection);
            return collection;
        }
        catch (Exception error) when (error is JsonException or ArgumentException or OverflowException)
        {
            throw new InvalidDataException("The subtitle format JSON is invalid.", error);
        }
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var resolver = AegiNextPersistenceContext.Default.WithAddedModifier(info =>
        {
            if (info.Kind == JsonTypeInfoKind.Object &&
                (info.Type.Namespace == typeof(SubtitleStylePreset).Namespace || info.Type.Namespace == typeof(SubtitleStyle).Namespace ||
                 info.Type == typeof(TimingPostProcessorOptions)))
            {
                foreach (var property in info.Properties)
                {
                    property.IsRequired = !(info.Type == typeof(SubtitleStylePreset) && property.Name == "timingPostProcessor") &&
                        !(info.Type == typeof(SubtitleStyle) && property.Name is "fontVariant" or "textAlign") &&
                        !(info.Type == typeof(SubtitleFontVariant) && property.Name == "postScriptName") &&
                        !(info.Type == typeof(SubtitleInlineStyleOverride) && property.Name is "fontVariant" or "clearFontVariant");
                }
            }
        });
        var result = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            MaxDepth = 16,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true,
            TypeInfoResolver = resolver
        };
        AegiNextPersistenceContext.AddStrictEnumConverters(result);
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
