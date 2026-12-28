using System.Buffers;
using AegiNext.Application.Fonts;
using AegiNext.Application.Speakers;
using AegiNext.Core.Fonts;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace AegiNext.Application.Presets;

internal static class EffectLibraryManifestStore
{
    internal const int MAXIMUM_FILE_BYTES = 4 * 1024 * 1024;
    private static readonly UTF8Encoding strictUtf8 = new(false, true);
    private static readonly SearchValues<char> hexadecimal = SearchValues.Create("0123456789abcdef");
    private static readonly JsonSerializerOptions options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        MaxDepth = 8,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        Converters = { new MediaTimeJsonConverter(), new JsonStringEnumConverter<SpeakerVoiceOriginKind>(allowIntegerValues: false) },
        TypeInfoResolver = AegiNextPersistenceContext.Default
    };
    private static readonly JsonTypeInfo<EffectLibraryManifest> typeInfo = (JsonTypeInfo<EffectLibraryManifest>)options.GetTypeInfo(typeof(EffectLibraryManifest));

    internal static byte[] Serialize(EffectLibraryManifest manifest)
    {
        Validate(manifest);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(manifest, typeInfo);
        if (bytes.Length > MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("The effect library manifest exceeds the size budget.");
        }
        return bytes;
    }

    internal static EffectLibraryManifest? DeserializeCurrent(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("The effect library manifest exceeds the size budget.");
        }
        try
        {
            _ = strictUtf8.GetCharCount(bytes);
            using var document = JsonDocument.Parse(bytes.ToArray(), new() { MaxDepth = 8 });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException("The effect library manifest must be a JSON object.");
            }
            RejectDuplicateKeys(document.RootElement);
            if (!document.RootElement.TryGetProperty("version", out var version) || !version.TryGetInt32(out var number) || number is < 1 or > 7)
            {
                throw new InvalidDataException("The effect library manifest version is invalid.");
            }
            if (number == 1)
            {
                return null;
            }
            var manifest = document.RootElement.Deserialize(typeInfo) ??
                throw new JsonException("The effect library manifest cannot be null.");
            Validate(manifest);
            return manifest;
        }
        catch (Exception error) when (error is JsonException or ArgumentException or OverflowException)
        {
            throw new InvalidDataException("The effect library manifest is not valid UTF-8 JSON.", error);
        }
    }

    internal static Guid EntryIdentity(string? name, string extension)
    {
        if (name is null || name.Length != 97 + extension.Length || name[32] != '-' ||
            !name.EndsWith(extension, StringComparison.Ordinal) ||
            !Guid.TryParseExact(name.AsSpan(0, 32), "N", out var id) || id == Guid.Empty ||
            name.AsSpan(0, 32).ContainsAnyExcept(hexadecimal) ||
            name.AsSpan(33, 64).ContainsAnyExcept(hexadecimal))
        {
            throw new InvalidDataException("The file name of the effect library entry must contain the standard identifier and SHA-256.");
        }
        return id;
    }

    private static void Validate(EffectLibraryManifest manifest)
    {
        if (manifest.Version is < 2 or > 7 || manifest.Revision == Guid.Empty || manifest.Styles.IsDefault || manifest.Effects.IsDefault || manifest.FontFamilies.IsDefault ||
            (manifest.Version == 2 ? !manifest.Voices.IsDefault || manifest.LegacyVoicesMigrated : manifest.Voices.IsDefault) ||
            (manifest.Version >= 4 ? manifest.ExportPresets.IsDefault : !manifest.ExportPresets.IsDefault) ||
            (manifest.Version == 7 ? manifest.Blocks.IsDefaultOrEmpty || manifest.Blocks.Length > EffectBlockStore.MAXIMUM_COUNT : !manifest.Blocks.IsDefault) ||
            manifest.Styles.Length > 256 || manifest.Effects.Length > 512)
        {
            throw new InvalidDataException("The effect library manifest version, revision, or entry count is invalid.");
        }
        var families = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var family in manifest.FontFamilies)
        {
            if (family is null || family.Files.IsDefaultOrEmpty || !families.Add(family.FamilyName))
            {
                throw new InvalidDataException("The font family list is invalid or contains duplicates.");
            }
            FontFamilyBundleValidator.ValidateFamilyName(family.FamilyName);
            var files = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in family.Files)
            {
                if (file is null || !files.Add(PrivateFontFiles.Name(file.Sha256)) || string.IsNullOrWhiteSpace(file.FileName))
                {
                    throw new InvalidDataException("The list of font files is invalid or contains duplicates.");
                }
            }
        }
        var styles = new HashSet<Guid>();
        foreach (var name in manifest.Styles)
        {
            if (!styles.Add(EntryIdentity(name, ".json")))
            {
                throw new InvalidDataException("The effect library manifest contains duplicate style IDs.");
            }
        }
        var effects = new HashSet<Guid>();
        foreach (var name in manifest.Effects)
        {
            if (!effects.Add(EntryIdentity(name, ".aegieffect")))
            {
                throw new InvalidDataException("The effect library manifest contains duplicate effect IDs.");
            }
        }
        if (!manifest.Blocks.IsDefault)
        {
            var blocks = new HashSet<Guid>();
            foreach (var name in manifest.Blocks)
            {
                if (!blocks.Add(EntryIdentity(name, EffectBlockStore.EXTENSION)))
                {
                    throw new InvalidDataException("The resource manifest contains duplicate block IDs.");
                }
            }
        }
        if (!manifest.Voices.IsDefault)
        {
            SpeakerVoiceContent.ValidateReferences(manifest.Voices, expectOrigins: manifest.Version == 5, extended: manifest.Version >= 6);
        }
        if (!manifest.ExportPresets.IsDefault)
        {
            var exports = new HashSet<Guid>();
            foreach (var name in manifest.ExportPresets)
            {
                if (!exports.Add(EntryIdentity(name, ".aegiexports")))
                {
                    throw new InvalidDataException("The resource manifest contains duplicate video export preset IDs.");
                }
            }
        }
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
                    throw new JsonException("The effect library manifest contains duplicate fields.");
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
