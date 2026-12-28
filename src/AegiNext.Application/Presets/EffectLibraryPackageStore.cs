using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using AegiNext.Application.EffectDesigns;
using AegiNext.Application.Fonts;
using AegiNext.Application.Speakers;
using AegiNext.Core.Fonts;
using AegiNext.Core.Presets;
using AegiNext.Export.Presets;

namespace AegiNext.Application.Presets;

/// <summary>Reads and writes the current effect library ZIP exchange package with a strict manifest, original font files, and SHA-256 digests.</summary>
public static class EffectLibraryPackageStore
{
    [SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "The project budget constant is set to ALL_UPPER.")]
    public const int MAXIMUM_FILE_BYTES = 1024 * 1024 * 1024;
    private const int MAXIMUM_MANIFEST_BYTES = 4 * 1024 * 1024;
    private const int MAXIMUM_ENTRY_COUNT = 16384;
    private const string MANIFEST_NAME = "manifest.json";
    private static readonly UTF8Encoding strictUtf8 = new(false, true);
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

    private static readonly JsonTypeInfo<EffectLibraryPackageManifest> typeInfo = (JsonTypeInfo<EffectLibraryPackageManifest>)options.GetTypeInfo(typeof(EffectLibraryPackageManifest));

    /// <summary>Streaming read and comprehensive verification of the effect library package. No decompression to the file system is required.</summary>
    public static Task<EffectLibraryPackage> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        return LoadCoreAsync(path, EffectLibraryArchiveKind.LIBRARY, cancellationToken);
    }

    /// <summary>Prepares the effect library package and replaces it atomically.</summary>
    public static Task SaveAsync(EffectLibraryPackage package, string path, CancellationToken cancellationToken = default)
    {
        return SaveAsync(package, path, null, cancellationToken);
    }

    /// <summary>Stages the output as a streaming ZIP and enters the host commit stage once all data has been written.</summary>
    public static Task SaveAsync(EffectLibraryPackage package, string path, Action? beforeCommit,
        CancellationToken cancellationToken = default)
    {
        return SaveCoreAsync(package, path, EffectLibraryArchiveKind.LIBRARY, beforeCommit, cancellationToken);
    }

    /// <summary>Encodes the effect library exchange package and deduplicates font, WAV and voice model files by SHA-256.</summary>
    public static byte[] Serialize(EffectLibraryPackage package, CancellationToken cancellationToken = default)
    {
        return SerializeCore(package, EffectLibraryArchiveKind.LIBRARY, cancellationToken);
    }

    /// <summary>Rejects unsupported versions, unknown or duplicate entries, incomplete packages, digest mismatches, and packages that exceed the size budget.</summary>
    public static EffectLibraryPackage Deserialize(ReadOnlySpan<byte> bytes, CancellationToken cancellationToken = default)
    {
        return DeserializeCore(bytes, EffectLibraryArchiveKind.LIBRARY, cancellationToken);
    }

    internal static async Task<EffectLibraryPackage> LoadCoreAsync(string path, EffectLibraryArchiveKind kind, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (stream.Length > MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("The exchange package exceeds 1 GiB.");
        }
        return ReadArchive(stream, kind, cancellationToken);
    }

    internal static async Task SaveCoreAsync(EffectLibraryPackage package, string path, EffectLibraryArchiveKind kind,
        Action? beforeCommit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var files = Prepare(package, kind, cancellationToken);
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                65536, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                WriteArchive(stream, files, cancellationToken);
                if (stream.Length > MAXIMUM_FILE_BYTES)
                {
                    throw new InvalidDataException("The exchange package exceeds 1 GiB.");
                }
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

    internal static byte[] SerializeCore(EffectLibraryPackage package, EffectLibraryArchiveKind kind, CancellationToken cancellationToken)
    {
        var files = Prepare(package, kind, cancellationToken);
        using var buffer = new MemoryStream();
        WriteArchive(buffer, files, cancellationToken);
        if (buffer.Length > MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("The exchange package exceeds 1 GiB.");
        }
        return buffer.ToArray();
    }

    internal static EffectLibraryPackage DeserializeCore(ReadOnlySpan<byte> bytes, EffectLibraryArchiveKind kind, CancellationToken cancellationToken)
    {
        if (bytes.Length > MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("The exchange package exceeds 1 GiB.");
        }
        using var stream = new MemoryStream(bytes.ToArray(), false);
        return ReadArchive(stream, kind, cancellationToken);
    }

    private static Dictionary<string, ReadOnlyMemory<byte>> Prepare(EffectLibraryPackage package, EffectLibraryArchiveKind kind,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(package);
        cancellationToken.ThrowIfCancellationRequested();
        _ = SubtitleStylePresetMetadataStore.Serialize(package.Styles);
        _ = EffectScriptPresetStore.Serialize(package.Effects);
        EffectBlockStore.ValidateCollection(package.Blocks);
        if (kind != EffectLibraryArchiveKind.LIBRARY && !package.Blocks.IsEmpty)
        {
            throw new InvalidDataException("Only a resource package may include reusable effect blocks.");
        }
        VideoExportPresetValidator.Validate(package.ExportPresets);
        if (kind != EffectLibraryArchiveKind.LIBRARY && !package.ExportPresets.Presets.IsEmpty)
        {
            throw new InvalidDataException("Only a resource package may include video export presets.");
        }
        PrivateFontFiles.ValidateCoverage(package.Styles, package.FontFamilies, package.IncludesFonts);
        if (kind == EffectLibraryArchiveKind.STYLES && (!package.Effects.Presets.IsEmpty || !package.Voices.IsEmpty))
        {
            throw new InvalidDataException("The style package cannot contain any effects or voice samples.");
        }
        if (kind == EffectLibraryArchiveKind.VOICE &&
            (package.Voices.Length != 1 || !package.Styles.Presets.IsEmpty || !package.Effects.Presets.IsEmpty || package.IncludesFonts))
        {
            throw new InvalidDataException("A standalone voice library file must contain exactly one character.");
        }
        var files = new Dictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal);
        var styles = ImmutableArray.CreateBuilder<EffectLibraryPackageFile>();
        foreach (var preset in package.Styles.Presets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = $"styles/{preset.Id:N}.json";
            var bytes = SubtitleStylePresetMetadataStore.Serialize(new() { Presets = [preset] });
            files.Add(path, bytes);
            styles.Add(new() { Path = path, Sha256 = Digest(bytes) });
        }
        var effects = ImmutableArray.CreateBuilder<EffectLibraryPackageFile>();
        foreach (var preset in package.Effects.Presets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = $"effects/{preset.Id:N}.aegieffect";
            var bytes = EffectScriptPresetStore.SerializePreset(preset);
            files.Add(path, bytes);
            effects.Add(new() { Path = path, Sha256 = Digest(bytes) });
        }
        var blocks = ImmutableArray.CreateBuilder<EffectLibraryPackageFile>();
        foreach (var block in package.Blocks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = $"blocks/{block.Id:N}{EffectBlockStore.EXTENSION}";
            var bytes = EffectBlockStore.Serialize(block);
            files.Add(path, bytes);
            blocks.Add(new() { Path = path, Sha256 = Digest(bytes) });
        }
        var exports = ImmutableArray.CreateBuilder<EffectLibraryPackageFile>();
        foreach (var preset in package.ExportPresets.Presets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = $"exports/{preset.Id:N}.aegiexports";
            var bytes = VideoExportPresetStore.Serialize(new() { Presets = [preset] });
            files.Add(path, bytes);
            exports.Add(new() { Path = path, Sha256 = Digest(bytes) });
        }
        foreach (var font in package.FontFamilies.SelectMany(family => family.Files).OrderBy(file => file.Sha256, StringComparer.Ordinal))
        {
            files.TryAdd("fonts/" + PrivateFontFiles.Name(font.Sha256), font.Data.AsMemory());
        }
        foreach (var (sha256, sample) in SpeakerVoiceContent.CollectAudio(package.Voices))
        {
            cancellationToken.ThrowIfCancellationRequested();
            files.Add(VoicePath(sha256), sample.WavData.AsMemory());
        }
        var hasOrigins = SpeakerVoiceContent.HasOrigins(package.Voices);
        var extended = package.Voices.Any(voice => voice.IsPartial || !voice.Models.IsDefaultOrEmpty);
        var references = package.Voices.IsEmpty ? default : SpeakerVoiceContent.References(package.Voices, extended, exchange: true);
        if (!references.IsDefault)
        {
            SpeakerVoiceContent.ValidateReferences(references, hasOrigins, extended, exchange: true);
        }
        foreach (var model in package.Voices.SelectMany(voice => voice.Models))
        {
            cancellationToken.ThrowIfCancellationRequested();
            files.TryAdd(ModelPath(model.Sha256), model.Bytes.AsMemory());
        }
        var manifest = new EffectLibraryPackageManifest
        {
            Version = kind switch
            {
                EffectLibraryArchiveKind.LIBRARY when blocks.Count > 0 => 7,
                EffectLibraryArchiveKind.VOICE when extended => 3,
                EffectLibraryArchiveKind.LIBRARY when extended => 6,
                EffectLibraryArchiveKind.VOICE when hasOrigins => 2,
                EffectLibraryArchiveKind.LIBRARY when hasOrigins => 5,
                EffectLibraryArchiveKind.LIBRARY when exports.Count > 0 => 4,
                EffectLibraryArchiveKind.LIBRARY => package.Voices.IsEmpty ? 2 : 3,
                _ => 1
            },
            Format = ArchiveFormat(kind),
            Styles = styles.ToImmutable(), Effects = effects.ToImmutable(),
            Blocks = blocks.Count == 0 ? default : blocks.ToImmutable(),
            ExportPresets = exports.Count == 0 ? default : exports.ToImmutable(),
            IncludesFonts = package.IncludesFonts,
            FontFamilies = package.IncludesFonts ? PrivateFontFiles.References(package.FontFamilies) : [],
            Voices = references
        };
        var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, typeInfo);
        if (manifestBytes.Length > MAXIMUM_MANIFEST_BYTES || files.Count >= MAXIMUM_ENTRY_COUNT ||
            files.Values.Sum(bytes => (long)bytes.Length) + manifestBytes.Length > MAXIMUM_FILE_BYTES)
        {
            throw new InvalidDataException("The exchange package entry count, manifest, or deduplicated content exceeds the size budget.");
        }
        files.Add(MANIFEST_NAME, manifestBytes);
        return files;
    }

    private static EffectLibraryPackage ReadArchive(Stream stream, EffectLibraryArchiveKind kind, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            Span<byte> signature = stackalloc byte[4];
            if (stream.Read(signature) != 4 || !signature.SequenceEqual("PK\u0003\u0004"u8))
            {
                throw new InvalidDataException("This version cannot read legacy style or effect library exchange files. Export the library again using the current version.");
            }
            stream.Position = 0;
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, true);
            if (archive.Entries.Count is < 1 or > MAXIMUM_ENTRY_COUNT)
            {
                throw new InvalidDataException("The number of exchange package entries is invalid.");
            }
            var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
            long expanded = 0;
            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (entry.Length > EntryMaximum(entry.FullName) || !entries.TryAdd(entry.FullName, entry))
                {
                    throw new InvalidDataException("The exchange package contains duplicate entries or entries that exceed the size budget.");
                }
                expanded = checked(expanded + entry.Length);
                if (expanded > MAXIMUM_FILE_BYTES)
                {
                    throw new InvalidDataException("The uncompressed exchange package contents exceed 1 GiB.");
                }
            }
            if (!entries.TryGetValue(MANIFEST_NAME, out var manifestEntry))
            {
                throw new InvalidDataException("The exchange package is missing its manifest.");
            }
            var manifestBytes = ReadEntry(manifestEntry, MAXIMUM_MANIFEST_BYTES, cancellationToken);
            _ = strictUtf8.GetCharCount(manifestBytes);
            using var document = JsonDocument.Parse(manifestBytes, new() { MaxDepth = 8 });
            RejectDuplicateKeys(document.RootElement);
            var manifest = document.RootElement.Deserialize(typeInfo) ??
                throw new InvalidDataException("The exchange package manifest cannot be null.");
            if (!document.RootElement.TryGetProperty("includesFonts", out _))
            {
                manifest = manifest with { IncludesFonts = true };
            }
            if (!MatchesArchiveKind(manifest, kind) || manifest.Format != ArchiveFormat(kind) ||
                manifest.Styles.IsDefault || manifest.Effects.IsDefault || manifest.FontFamilies.IsDefault ||
                manifest.Styles.Length > 256 || manifest.Effects.Length > 512 || manifest.FontFamilies.Length > 256)
            {
                throw new InvalidDataException("The exchange package version is unsupported, or the manifest collections are invalid.");
            }
            if (!manifest.IncludesFonts && !manifest.FontFamilies.IsEmpty)
            {
                throw new InvalidDataException("Exchange packages that do not contain fonts cannot declare font files.");
            }
            var referenced = new HashSet<string>(StringComparer.Ordinal) { MANIFEST_NAME };
            var styles = ImmutableArray.CreateBuilder<SubtitleStylePreset>();
            foreach (var file in manifest.Styles)
            {
                var content = ReadReferenced(entries, referenced, file, "styles/", ".json", cancellationToken);
                var collection = SubtitleStylePresetMetadataStore.Deserialize(content);
                if (collection.Presets.Length != 1 || collection.Presets[0].Id != PathIdentity(file.Path, "styles/", ".json"))
                {
                    throw new InvalidDataException("The style identity within the package does not match the file path.");
                }
                styles.Add(collection.Presets[0]);
            }
            var effects = ImmutableArray.CreateBuilder<EffectScriptPreset>();
            foreach (var file in manifest.Effects)
            {
                var content = ReadReferenced(entries, referenced, file, "effects/", ".aegieffect", cancellationToken);
                var preset = EffectScriptPresetStore.DeserializePreset(content);
                if (preset.Id != PathIdentity(file.Path, "effects/", ".aegieffect"))
                {
                    throw new InvalidDataException("The effect identity in the package does not match the file path.");
                }
                effects.Add(preset);
            }
            var blocks = ImmutableArray.CreateBuilder<EffectBlock>();
            if (!manifest.Blocks.IsDefault)
            {
                foreach (var file in manifest.Blocks)
                {
                    var content = ReadReferenced(entries, referenced, file, "blocks/", EffectBlockStore.EXTENSION, cancellationToken);
                    blocks.Add(EffectBlockStore.Deserialize(content, PathIdentity(file.Path, "blocks/", EffectBlockStore.EXTENSION)));
                }
            }
            var exports = ImmutableArray.CreateBuilder<VideoExportPreset>();
            if (!manifest.ExportPresets.IsDefault)
            {
                foreach (var file in manifest.ExportPresets)
                {
                    var content = ReadReferenced(entries, referenced, file, "exports/", ".aegiexports", cancellationToken);
                    exports.Add(VideoExportPresetStore.DeserializeEntry(content, PathIdentity(file.Path, "exports/", ".aegiexports")));
                }
            }
            var fontData = new Dictionary<string, ImmutableArray<byte>>(StringComparer.Ordinal);
            var families = ImmutableArray.CreateBuilder<FontFamilyBundle>();
            foreach (var family in manifest.FontFamilies)
            {
                if (family is null || family.Files.IsDefaultOrEmpty)
                {
                    throw new InvalidDataException("The font family list is invalid.");
                }
                var files = ImmutableArray.CreateBuilder<EmbeddedSubtitleFont>();
                foreach (var file in family.Files)
                {
                    if (file is null)
                    {
                        throw new InvalidDataException("The font file reference cannot be set to null.");
                    }
                    var path = "fonts/" + PrivateFontFiles.Name(file.Sha256);
                    if (!fontData.TryGetValue(file.Sha256, out var data))
                    {
                        if (!entries.TryGetValue(path, out var entry))
                        {
                            throw new InvalidDataException("The exchange package is missing font files.");
                        }
                        var bytes = ReadEntry(entry, FontFamilyBundleValidator.MAXIMUM_FONT_BYTES, cancellationToken);
                        if (Digest(bytes) != file.Sha256)
                        {
                            throw new InvalidDataException("The font file does not match the SHA-256 digest in the manifest.");
                        }
                        data = System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(bytes);
                        fontData.Add(file.Sha256, data);
                        referenced.Add(path);
                    }
                    files.Add(new(file.FileName, file.Sha256, data));
                }
                families.Add(new(family.FamilyName, files.ToImmutable()));
            }
            var expectOrigins = kind == EffectLibraryArchiveKind.VOICE ? manifest.Version == 2 : manifest.Version == 5;
            var extended = kind == EffectLibraryArchiveKind.VOICE ? manifest.Version == 3 : manifest.Version == 6;
            if (manifest.Version == 7 && !manifest.Voices.IsDefaultOrEmpty)
            {
                extended = manifest.Voices[0] is { Models.IsDefault: false };
                expectOrigins = manifest.Voices.Any(voice => voice is { Samples.IsDefault: false } &&
                    voice.Samples.Any(sample => sample?.Origin is not null));
            }
            var voices = ReadVoices(manifest.Voices, expectOrigins, extended, entries, referenced, cancellationToken);
            if (entries.Count != referenced.Count)
            {
                throw new InvalidDataException("The exchange package contains entries omitted from the manifest.");
            }
            var result = new EffectLibraryPackage
            {
                Styles = new() { Presets = styles.ToImmutable() },
                Effects = new() { Presets = effects.ToImmutable() },
                Blocks = blocks.ToImmutable(),
                ExportPresets = new() { Presets = exports.ToImmutable() },
                IncludesFonts = manifest.IncludesFonts,
                FontFamilies = families.ToImmutable(),
                Voices = voices
            };
            _ = SubtitleStylePresetMetadataStore.Serialize(result.Styles);
            _ = EffectScriptPresetStore.Serialize(result.Effects);
            VideoExportPresetValidator.Validate(result.ExportPresets);
            PrivateFontFiles.ValidateCoverage(result.Styles, result.FontFamilies, result.IncludesFonts);
            return result;
        }
        catch (Exception error) when (error is ArgumentException or JsonException or OverflowException or NotSupportedException)
        {
            throw new InvalidDataException("The format of the exchange package is invalid.", error);
        }
    }

    private static bool MatchesArchiveKind(EffectLibraryPackageManifest manifest, EffectLibraryArchiveKind kind) => kind switch
    {
        _ when manifest.Version < 4 && !manifest.ExportPresets.IsDefault => false,
        _ when manifest.Version < 7 && !manifest.Blocks.IsDefault => false,
        EffectLibraryArchiveKind.STYLES => manifest.Version == 1 && manifest.Effects.IsEmpty && manifest.Voices.IsDefault,
        EffectLibraryArchiveKind.VOICE => manifest.Version is 1 or 2 or 3 && !manifest.Voices.IsDefault && manifest.Voices.Length == 1 &&
            manifest.Styles.IsEmpty && manifest.Effects.IsEmpty && !manifest.IncludesFonts,
        _ => manifest.Version switch
        {
            2 => manifest.Voices.IsDefault,
            3 => !manifest.Voices.IsDefaultOrEmpty,
            4 => !manifest.ExportPresets.IsDefaultOrEmpty,
            5 or 6 => !manifest.Voices.IsDefaultOrEmpty && (manifest.ExportPresets.IsDefault || !manifest.ExportPresets.IsEmpty),
            7 => !manifest.Blocks.IsDefaultOrEmpty && manifest.Blocks.Length <= EffectBlockStore.MAXIMUM_COUNT &&
                (manifest.Voices.IsDefault || !manifest.Voices.IsEmpty) && (manifest.ExportPresets.IsDefault || !manifest.ExportPresets.IsEmpty),
            _ => false
        }
    };

    private static string ArchiveFormat(EffectLibraryArchiveKind kind) => kind switch
    {
        EffectLibraryArchiveKind.STYLES => "aeginext.styles",
        EffectLibraryArchiveKind.VOICE => "aeginext.voice",
        _ => "aeginext.library"
    };

    private static string VoicePath(string sha256) => SpeakerVoiceContent.AUDIO_DIRECTORY + "/" + SpeakerVoiceContent.FileName(sha256);

    private static string ModelPath(string sha256) => SpeakerVoiceModelStore.DIRECTORY + "/" + SpeakerVoiceModelStore.FileName(sha256);

    private static ImmutableArray<SpeakerVoiceProfile> ReadVoices(ImmutableArray<SpeakerVoiceProfileReference> references, bool expectOrigins,
        bool extended, Dictionary<string, ZipArchiveEntry> entries, HashSet<string> referenced, CancellationToken cancellationToken)
    {
        if (references.IsDefault)
        {
            return [];
        }
        SpeakerVoiceContent.ValidateReferences(references, expectOrigins, extended, exchange: true);
        var models = new Dictionary<string, SpeakerVoiceModel>(StringComparer.Ordinal);
        var audio = new Dictionary<string, SpeakerVoiceClip>(StringComparer.Ordinal);
        var voices = ImmutableArray.CreateBuilder<SpeakerVoiceProfile>(references.Length);
        foreach (var reference in references)
        {
            var samples = ImmutableArray.CreateBuilder<SpeakerVoiceClip>(reference.Samples.Length);
            foreach (var sample in reference.Samples)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!audio.TryGetValue(sample.Sha256, out var clip))
                {
                    var path = VoicePath(sample.Sha256);
                    if (!entries.TryGetValue(path, out var entry))
                    {
                        throw new InvalidDataException("The exchange package is missing a voice sample WAV file.");
                    }
                    var bytes = ReadEntry(entry, SpeakerVoicePcm.MAXIMUM_FILE_BYTES, cancellationToken);
                    clip = new(ImmutableCollectionsMarshal.AsImmutableArray(bytes), sample.AddedAtUtc, sample.Origin);
                    if (clip.Sha256 != sample.Sha256)
                    {
                        throw new InvalidDataException("The voice sample WAV file does not match the SHA-256 digest in the manifest.");
                    }
                    audio.Add(sample.Sha256, clip);
                    referenced.Add(path);
                }
                samples.Add(clip.WithMetadata(sample.AddedAtUtc, sample.Origin));
            }
            var versions = ImmutableArray.CreateBuilder<SpeakerVoiceModel>();
            if (extended)
            {
                foreach (var version in reference.Models)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!models.TryGetValue(version.Sha256, out var model))
                    {
                        var path = ModelPath(version.Sha256);
                        if (!entries.TryGetValue(path, out var entry))
                        {
                            throw new InvalidDataException("A referenced voice model is missing from the package.");
                        }
                        var bytes = ReadEntry(entry, MAXIMUM_FILE_BYTES, cancellationToken);
                        model = SpeakerVoiceModelStore.Deserialize(reference.Id, version, bytes, cancellationToken);
                        models.Add(version.Sha256, model);
                        referenced.Add(path);
                    }
                    versions.Add(model.WithReference(reference.Id, version));
                }
            }
            voices.Add(new(reference.Speaker, samples.MoveToImmutable())
            {
                Models = versions.ToImmutable(),
                LastModelVersion = versions.Count == 0 ? 0 : versions.Max(version => version.Version),
                IsPartial = extended
            });
        }
        return voices.MoveToImmutable();
    }

    private static byte[] ReadReferenced(Dictionary<string, ZipArchiveEntry> entries, HashSet<string> referenced,
        EffectLibraryPackageFile file, string prefix, string extension, CancellationToken cancellationToken)
    {
        if (file is null)
        {
            throw new InvalidDataException("An exchange package manifest entry is invalid.");
        }
        _ = PrivateFontFiles.Name(file.Sha256);
        _ = PathIdentity(file.Path, prefix, extension);
        if (!referenced.Add(file.Path) || !entries.TryGetValue(file.Path, out var entry))
        {
            throw new InvalidDataException("The exchange package manifest contains duplicate paths or references missing files.");
        }
        var bytes = ReadEntry(entry, EntryMaximum(file.Path), cancellationToken);
        if (Digest(bytes) != file.Sha256)
        {
            throw new InvalidDataException("The exchange package entry does not match the SHA-256 digest in the manifest.");
        }
        return bytes;
    }

    private static int EntryMaximum(string name)
    {
        if (name == MANIFEST_NAME)
        {
            return MAXIMUM_MANIFEST_BYTES;
        }
        if (name.StartsWith("styles/", StringComparison.Ordinal))
        {
            _ = PathIdentity(name, "styles/", ".json");
            return SubtitleStylePresetMetadataStore.MAXIMUM_FILE_BYTES;
        }
        if (name.StartsWith("blocks/", StringComparison.Ordinal))
        {
            _ = PathIdentity(name, "blocks/", EffectBlockStore.EXTENSION);
            return EffectBlockStore.MAXIMUM_FILE_BYTES;
        }
        if (name.StartsWith("exports/", StringComparison.Ordinal))
        {
            _ = PathIdentity(name, "exports/", ".aegiexports");
            return VideoExportPresetStore.MAXIMUM_FILE_BYTES;
        }
        if (name.StartsWith("fonts/", StringComparison.Ordinal) && name.Length == 75 && name.EndsWith(".font", StringComparison.Ordinal))
        {
            _ = PrivateFontFiles.Name(name[6..70]);
            return FontFamilyBundleValidator.MAXIMUM_FONT_BYTES;
        }
        const string MODEL_PREFIX = SpeakerVoiceModelStore.DIRECTORY + "/";
        if (name.StartsWith(MODEL_PREFIX, StringComparison.Ordinal) && name.Length == MODEL_PREFIX.Length + 64 + SpeakerVoiceModelStore.EXTENSION.Length &&
            name.EndsWith(SpeakerVoiceModelStore.EXTENSION, StringComparison.Ordinal))
        {
            _ = SpeakerVoiceModelStore.FileName(name.Substring(MODEL_PREFIX.Length, 64));
            return MAXIMUM_FILE_BYTES;
        }
        const string VOICE_PREFIX = SpeakerVoiceContent.AUDIO_DIRECTORY + "/";
        if (name.StartsWith(VOICE_PREFIX, StringComparison.Ordinal) && name.Length == VOICE_PREFIX.Length + 64 + SpeakerVoiceContent.WAV_EXTENSION.Length &&
            name.EndsWith(SpeakerVoiceContent.WAV_EXTENSION, StringComparison.Ordinal))
        {
            _ = SpeakerVoiceContent.FileName(name.Substring(VOICE_PREFIX.Length, 64));
            return SpeakerVoicePcm.MAXIMUM_FILE_BYTES;
        }
        _ = PathIdentity(name, "effects/", ".aegieffect");
        return EffectScriptPresetStore.MAXIMUM_FILE_BYTES;
    }

    private static Guid PathIdentity(string? path, string prefix, string extension)
    {
        if (path is null || path.Length != prefix.Length + 32 + extension.Length ||
            !path.StartsWith(prefix, StringComparison.Ordinal) || !path.EndsWith(extension, StringComparison.Ordinal) ||
            !Guid.TryParseExact(path.AsSpan(prefix.Length, 32), "N", out var id) || id == Guid.Empty ||
            path.AsSpan(prefix.Length, 32).ContainsAnyExcept("0123456789abcdef"))
        {
            throw new InvalidDataException("The exchange package contains unknown or illegal paths.");
        }
        return id;
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry, int maximum, CancellationToken cancellationToken)
    {
        if (entry.Length > maximum)
        {
            throw new InvalidDataException("An exchange package entry exceeds the size budget.");
        }
        using var stream = entry.Open();
        var bytes = new byte[checked((int)entry.Length)];
        var offset = 0;
        while (offset < bytes.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = stream.Read(bytes.AsSpan(offset, Math.Min(65536, bytes.Length - offset)));
            if (read == 0)
            {
                throw new InvalidDataException("The lengths of the exchange package entries are inconsistent.");
            }
            offset += read;
        }
        if (stream.ReadByte() != -1)
        {
            throw new InvalidDataException("The lengths of the exchange package entries are inconsistent.");
        }
        return bytes;
    }

    private static void WriteArchive(Stream destination, Dictionary<string, ReadOnlyMemory<byte>> files, CancellationToken cancellationToken)
    {
        using var archive = new ZipArchive(destination, ZipArchiveMode.Create, true);
        foreach (var file in files.OrderBy(file => file.Key == MANIFEST_NAME ? 0 : 1).ThenBy(file => file.Key, StringComparer.Ordinal))
        {
            using var stream = archive.CreateEntry(file.Key, CompressionLevel.Optimal).Open();
            var data = file.Value.Span;
            while (!data.IsEmpty)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var count = Math.Min(data.Length, 65536);
                stream.Write(data[..count]);
                data = data[count..];
            }
        }
    }

    private static string Digest(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static void RejectDuplicateKeys(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                {
                    throw new JsonException("The exchange package manifest contains duplicate fields.");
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
