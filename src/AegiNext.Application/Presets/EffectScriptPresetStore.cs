using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Diagnostics.CodeAnalysis;
using AegiNext.Core.Effects;

namespace AegiNext.Application.Presets;

/// <summary>The personal script JSON library and the .aegifx text exchange file are stored in a strict, atomic manner.</summary>
public static class EffectScriptPresetStore
{
    /// <summary>The maximum capacity of the UTF-8 documentation for personal script libraries.</summary>
    [SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "The exchange file size limit follows the project's ALL_UPPER constant naming convention.")]
    public const int MAXIMUM_FILE_BYTES = 8 * 1024 * 1024;
    private static readonly UTF8Encoding utf8 = new(false, true);
    private static readonly JsonSerializerOptions options = CreateOptions();
    private static readonly JsonTypeInfo<EffectScriptPresetDocument> typeInfo = (JsonTypeInfo<EffectScriptPresetDocument>)options.GetTypeInfo(typeof(EffectScriptPresetDocument));

    /// <summary>Read and verify the personal database in its entirety, without modifying the disk or the caller's snapshot.</summary>
    public static async Task<EffectScriptPresetDocument> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        var bytes = await PresetFileReader.ReadAsync(path, MAXIMUM_FILE_BYTES, cancellationToken).ConfigureAwait(false);
        return Deserialize(bytes);
    }

    /// <summary>After fully verifying the personal script library, a bounded UTF-8 JSON is generated.</summary>
    public static byte[] Serialize(EffectScriptPresetDocument collection)
    {
        EffectScriptPresetService.Validate(collection);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(collection, typeInfo);
        if (bytes.Length > MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("The effect script library has exceeded 8 MiB.");
        }

        return bytes;
    }

    /// <summary>Reject any illegal UTF-8, duplicate, unknown, or missing fields. Ensure that all individual scripts are valid.</summary>
    public static EffectScriptPresetDocument Deserialize(ReadOnlySpan<byte> json)
    {
        if (json.Length > MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("The effect script library has exceeded 8 MiB.");
        }

        try
        {
            _ = utf8.GetCharCount(json);
            using var document = JsonDocument.Parse(json.ToArray(), new() { MaxDepth = 8 });
            ValidateKeys(document.RootElement);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out _) || !root.TryGetProperty("presets", out _))
            {
                throw new JsonException("The script library lacks versions or template collections.");
            }

            var collection = root.Deserialize(typeInfo) ?? throw new JsonException("The script library cannot be set to null.");
            EffectScriptPresetService.Validate(collection);
            return collection;
        }
        catch (Exception error) when (error is JsonException or ArgumentException or OverflowException)
        {
            throw new InvalidDataException("The effect script library is not a valid UTF-8 JSON.", error);
        }
    }

    /// <summary>After verification, the atoms are saved. If there are any cancellations, failures, or illegal inputs, the original file will be retained.</summary>
    public static Task SaveAsync(EffectScriptPresetDocument collection, string path, CancellationToken cancellationToken = default)
    {
        return SaveAsync(collection, path, null, cancellationToken);
    }

    /// <summary>Prepares the library file and invokes the commit boundary immediately before atomic replacement.</summary>
    public static Task SaveAsync(EffectScriptPresetDocument collection, string path, Action? beforeCommit,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return WriteAtomicAsync(path, Serialize(collection), beforeCommit, cancellationToken);
    }

    /// <summary>Read the .aegieffect file in a strict single-item format. Maintain the existing identities, display names, and the original script text.</summary>
    public static async Task<EffectScriptPreset> ReadPresetAsync(string path, CancellationToken cancellationToken = default)
    {
        var bytes = await PresetFileReader.ReadAsync(path, MAXIMUM_FILE_BYTES, cancellationToken).ConfigureAwait(false);
        return DeserializePreset(bytes);
    }

    /// <summary>Encode a personal effect template as a single exchange file that follows the versioned footfile documentation.</summary>
    public static byte[] SerializePreset(EffectScriptPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        return Serialize(new() { Presets = [preset] });
    }

    /// <summary>Reject empty sets, multi-set structures, and any complete effect files that do not comply with individual template constraints.</summary>
    public static EffectScriptPreset DeserializePreset(ReadOnlySpan<byte> bytes)
    {
        var document = Deserialize(bytes);
        if (document.Presets.Length != 1)
        {
            throw new InvalidDataException("A complete effect file must include a template.");
        }
        return document.Presets[0];
    }

    /// <summary>After verifying the complete personal template, perform atomic writing to .aegieffect. If there is a failure, or if you decide to abandon the existing files, proceed as necessary.</summary>
    public static Task WritePresetAsync(EffectScriptPreset preset, string path, CancellationToken cancellationToken = default)
    {
        return WritePresetAsync(preset, path, null, cancellationToken);
    }

    /// <summary>After the complete template is prepared, call the host commit boundary before atomic replacement.</summary>
    public static Task WritePresetAsync(EffectScriptPreset preset, string path, Action? beforeCommit,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return WriteAtomicAsync(path, SerializePreset(preset), beforeCommit, cancellationToken);
    }

    /// <summary>Read a single interchangeable script, using the strict UTF-8 standard, and return the same source file after parsing.</summary>
    public static async Task<EffectScriptTemplate> ReadScriptAsync(string path, CancellationToken cancellationToken = default)
    {
        var bytes = await PresetFileReader.ReadAsync(path, EffectScriptParser.MAXIMUM_SOURCE_CHARACTERS * 4, cancellationToken).ConfigureAwait(false);
        string source;
        try
        {
            source = utf8.GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException error)
        {
            throw new InvalidDataException("Effect scripts must be encoded using UTF-8.", error);
        }

        return new(source, EffectScriptParser.Parse(source));
    }

    /// <summary>Export the original text of built-in or personal scripts in the format of independent UTF-8 .aegifx files.</summary>
    public static Task WriteScriptAsync(string source, string path, CancellationToken cancellationToken = default)
    {
        return WriteScriptAsync(source, path, null, cancellationToken);
    }

    /// <summary>Prepares an exchanged script and invokes the commit boundary immediately before atomic replacement.</summary>
    public static Task WriteScriptAsync(string source, string path, Action? beforeCommit,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = EffectScriptParser.Parse(source);
        return WriteAtomicAsync(path, utf8.GetBytes(source), beforeCommit, cancellationToken);
    }

    private static async Task WriteAtomicAsync(string path, byte[] bytes, Action? beforeCommit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();
        if (bytes.Length > MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("The effect script files exceed 8 MiB.");
        }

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

    private static void ValidateKeys(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                {
                    throw new JsonException($"Duplicated fields: {property.Name}.");
                }

                ValidateKeys(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                ValidateKeys(item);
            }
        }
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var resolver = AegiNextPersistenceContext.Default.WithAddedModifier(info =>
        {
            if (info.Kind == JsonTypeInfoKind.Object &&
                (info.Type == typeof(EffectScriptPresetDocument) || info.Type == typeof(EffectScriptPreset)))
            {
                foreach (var property in info.Properties)
                {
                    property.IsRequired = true;
                }
            }
        });
        return new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true,
            TypeInfoResolver = resolver,
            MaxDepth = 8
        };
    }
}
