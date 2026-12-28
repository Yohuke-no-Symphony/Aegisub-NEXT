using System.Collections.Immutable;
using System.Security.Cryptography;
using AegiNext.Core.Presets;
using AegiNext.Core.Fonts;
using AegiNext.Application.EffectDesigns;
using AegiNext.Application.Fonts;
using AegiNext.Application.Speakers;
using AegiNext.Export.Presets;

namespace AegiNext.Application.Presets;

/// <summary>Stores the shared effect library in immutable entry files with an atomic manifest. Publishes the complete snapshot after a successful commit.</summary>
public sealed partial class EffectLibraryRepository : IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Lock lifetime = new();
    private readonly string leasePath;
    private EffectLibrarySnapshot snapshot = new();
    private EffectLibraryManifest? manifest;
    private ImmutableArray<Exception> maintenanceErrors = [];
    private bool disposed;
    private int operations;

    /// <summary>Use the effect libraries provided by the host, as well as the private font directories. The directories from older versions will be kept as they are, without any changes being made to their contents.</summary>
    public EffectLibraryRepository(string absoluteDirectoryPath, string? absoluteFontDirectoryPath = null)
    {
        DirectoryPath = Path.TrimEndingDirectorySeparator(AbsolutePath(absoluteDirectoryPath, nameof(absoluteDirectoryPath)));
        FontDirectoryPath = AbsolutePath(absoluteFontDirectoryPath ?? Path.Combine(Path.GetDirectoryName(DirectoryPath)!, "fonts"),
            nameof(absoluteFontDirectoryPath));
        ManifestPath = Path.Combine(DirectoryPath, "manifest.json");
        leasePath = DirectoryPath + ".lock";
    }

    public string FontDirectoryPath { get; }
    public string DirectoryPath { get; }
    public string ManifestPath { get; }
    public EffectLibrarySnapshot Snapshot => Volatile.Read(ref snapshot);
    public event EventHandler<EffectLibraryChangedEventArgs>? Changed;

    /// <summary>Reports errors while cleaning up old entries or font files after a successful commit. The commit remains successful.</summary>
    public ImmutableArray<Exception> MaintenanceErrors
    {
        get
        {
            lock (lifetime)
            {
                return maintenanceErrors;
            }
        }
    }

    /// <summary>Perform a complete validation of the current database; when loading old versions of directories for the first time, archive them as they are, starting from an empty database.</summary>
    public Task LoadAsync(CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(() => ReadAsync(cancellationToken, verifyUnchanged: true), cancellationToken);
    }

    /// <summary>Publishes a new on-disk revision when another process changed the library.</summary>
    public Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(() => ReadAsync(cancellationToken), cancellationToken);
    }

    /// <summary>Within the shared commit lock, modifications are made based on the current style collection. Personal effect updates are retained during the same period.</summary>
    public Task UpdateStylesAsync(Func<SubtitleStylePresetCollection, SubtitleStylePresetCollection> update,
        Action? beforeCommit = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        return UpdateCoreAsync(null, current => current with { Styles = update(current.Styles) }, beforeCommit, cancellationToken);
    }

    /// <summary>Within the shared commit lock, modify based on the current personal effect collection, while retaining the updates from the same period.</summary>
    public Task UpdateEffectsAsync(Func<EffectScriptPresetDocument, EffectScriptPresetDocument> update,
        Action? beforeCommit = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        return UpdateCoreAsync(null, current => current with { Effects = update(current.Effects) }, beforeCommit, cancellationToken);
    }

    /// <summary>Updates reusable blocks against the latest library revision while preserving other resources.</summary>
    public Task UpdateBlocksAsync(Func<ImmutableArray<EffectBlock>, ImmutableArray<EffectBlock>> update,
        Action? beforeCommit = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        return UpdateCoreAsync(null, current => current with { Blocks = update(current.Blocks) }, beforeCommit, cancellationToken);
    }

    /// <summary>Commits a change only if the expected revision is still current after refreshing from disk.</summary>
    public Task UpdateAsync(Guid expectedRevision, Func<EffectLibrarySnapshot, EffectLibrarySnapshot> update,
        Action? beforeCommit = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        return UpdateCoreAsync(expectedRevision, update, beforeCommit, cancellationToken);
    }

    /// <summary>Commit a permutation of all identities in one category against the displayed revision.</summary>
    public Task ReorderAsync(Guid expectedRevision, EffectLibraryItemKind kind, IReadOnlyList<Guid> orderedIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(orderedIds);
        var ids = orderedIds.ToArray();
        return UpdateAsync(expectedRevision, current => kind switch
        {
            EffectLibraryItemKind.STYLE => current with
            {
                Styles = current.Styles with { Presets = Reorder(current.Styles.Presets, ids, item => item.Id) }
            },
            EffectLibraryItemKind.EFFECT => current with
            {
                Effects = current.Effects with { Presets = Reorder(current.Effects.Presets, ids, item => item.Id) }
            },
            EffectLibraryItemKind.BLOCK => current with
            {
                Blocks = Reorder(current.Blocks, ids, item => item.Id)
            },
            EffectLibraryItemKind.VOICE => current with
            {
                Voices = Reorder(current.Voices, ids, item => item.Speaker.Id)
            },
            EffectLibraryItemKind.EXPORT_PRESET => current with
            {
                ExportPresets = current.ExportPresets with { Presets = Reorder(current.ExportPresets.Presets, ids, item => item.Id) }
            },
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        }, cancellationToken: cancellationToken);
    }

    private static ImmutableArray<T> Reorder<T>(ImmutableArray<T> items, Guid[] ids, Func<T, Guid> identity)
    {
        if (items.Length != ids.Length)
        {
            throw new InvalidDataException("A resource order must include every item in the category.");
        }
        var byId = items.ToDictionary(identity);
        var ordered = ImmutableArray.CreateBuilder<T>(ids.Length);
        foreach (var id in ids)
        {
            if (!byId.Remove(id, out var item))
            {
                throw new InvalidDataException("The resource order contains an unknown or duplicate identity.");
            }
            ordered.Add(item);
        }
        return ordered.MoveToImmutable();
    }

    /// <summary>Checks whether the export destination would overwrite the application-managed effect library or private font files.</summary>
    public bool IsManagedPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        return IsWithinDirectory(fullPath) || IsWithinFontDirectory(fullPath);
    }

    /// <summary>The host must wait for all operations to complete before disposal. The facades do not own this repository. A disposed repository rejects new operations.</summary>
    public void Dispose()
    {
        lock (lifetime)
        {
            if (disposed)
            {
                return;
            }
            if (operations != 0)
            {
                throw new InvalidOperationException("Please wait for the asynchronous operation of the effect library to complete before releasing the repository.");
            }
            disposed = true;
            gate.Dispose();
            Changed = null;
        }
    }

    internal Task EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        return RefreshAsync(cancellationToken);
    }

    internal Task UpdateContentAsync(Func<EffectLibrarySnapshot, EffectLibrarySnapshot> update,
        Action? beforeCommit = null, CancellationToken cancellationToken = default)
    {
        return UpdateCoreAsync(null, update, beforeCommit, cancellationToken);
    }

    private Task UpdateCoreAsync(Guid? expectedRevision, Func<EffectLibrarySnapshot, EffectLibrarySnapshot> update,
        Action? beforeCommit, CancellationToken cancellationToken)
    {
        return ExecuteAsync(async () =>
        {
            await ReadAsync(cancellationToken).ConfigureAwait(false);
            var current = Snapshot;
            if (expectedRevision is { } expected && current.Revision != expected)
            {
                throw new InvalidOperationException("The resource library has changed. Review the current selection and try again.");
            }
            var updated = update(current) ?? throw new InvalidDataException("The effect library update cannot return null.");
            await CommitAsync(updated, beforeCommit, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    private async Task ExecuteAsync(Func<Task> action, CancellationToken cancellationToken)
    {
        lock (lifetime)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            operations++;
        }
        var acquired = false;
        EffectLibrarySnapshot? previous = null;
        EffectLibrarySnapshot? current = null;
        try
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            previous = Snapshot;
            if (new FileInfo(leasePath).LinkTarget is not null)
            {
                throw new InvalidDataException("Symbolic links cannot be used for the effect library lock.");
            }
            using var lease = await EffectLibraryFileLease.AcquireAsync(leasePath, cancellationToken).ConfigureAwait(false);
            try
            {
                await action().ConfigureAwait(false);
            }
            finally
            {
                current = Snapshot;
            }
        }
        finally
        {
            if (acquired)
            {
                gate.Release();
            }
            try
            {
                if (previous is not null && current is not null && !ReferenceEquals(previous, current))
                {
                    Changed?.Invoke(this, new(previous, current));
                }
            }
            finally
            {
                lock (lifetime)
                {
                    operations--;
                }
            }
        }
    }

    private async Task ReadAsync(CancellationToken cancellationToken, bool verifyUnchanged = false)
    {
        if (Directory.Exists(ManifestPath))
        {
            throw new IOException("A directory exists at the effect library manifest path.");
        }
        var bytes = await ReadOptionalAsync(ManifestPath, EffectLibraryManifestStore.MAXIMUM_FILE_BYTES, cancellationToken).ConfigureAwait(false);
        if (bytes is not null)
        {
            var nextManifest = EffectLibraryManifestStore.DeserializeCurrent(bytes);
            if (nextManifest is null)
            {
                if (manifest is not null)
                {
                    throw new InvalidDataException("The current effect library manifest cannot be replaced with a legacy format.");
                }
                cancellationToken.ThrowIfCancellationRequested();
                RejectSymbolicLink(DirectoryPath);
                var archive = Path.TrimEndingDirectorySeparator(DirectoryPath) + $".legacy-{Guid.NewGuid():N}";
                Directory.Move(DirectoryPath, archive);
                return;
            }
            var sameRevision = manifest is not null && manifest.Revision == nextManifest.Revision;
            if (sameRevision && !SameEntries(manifest!, nextManifest))
            {
                throw new InvalidDataException("The same effect library revision cannot reference different entries.");
            }
            if (sameRevision && !verifyUnchanged)
            {
                return;
            }

            var styles = ImmutableArray.CreateBuilder<SubtitleStylePreset>();
            foreach (var name in nextManifest.Styles)
            {
                var content = await ReadEntryAsync("styles", name, ".json", SubtitleStylePresetMetadataStore.MAXIMUM_FILE_BYTES, cancellationToken).ConfigureAwait(false);
                var collection = SubtitleStylePresetMetadataStore.Deserialize(content);
                if (collection.Presets.Length != 1 || collection.Presets[0].Id != EffectLibraryManifestStore.EntryIdentity(name, ".json"))
                {
                    throw new InvalidDataException("The local style entry must contain a style corresponding to the file name.");
                }
                styles.Add(collection.Presets[0]);
            }
            var effects = ImmutableArray.CreateBuilder<EffectScriptPreset>();
            foreach (var name in nextManifest.Effects)
            {
                var content = await ReadEntryAsync("effects", name, ".aegieffect", EffectScriptPresetStore.MAXIMUM_FILE_BYTES, cancellationToken).ConfigureAwait(false);
                var preset = EffectScriptPresetStore.DeserializePreset(content);
                if (preset.Id != EffectLibraryManifestStore.EntryIdentity(name, ".aegieffect"))
                {
                    throw new InvalidDataException("The identity of the local effect entry does not match the file name.");
                }
                effects.Add(preset);
            }
            var blocks = ImmutableArray.CreateBuilder<EffectBlock>();
            if (!nextManifest.Blocks.IsDefault)
            {
                foreach (var name in nextManifest.Blocks)
                {
                    var content = await ReadEntryAsync("blocks", name, EffectBlockStore.EXTENSION, EffectBlockStore.MAXIMUM_FILE_BYTES,
                        cancellationToken).ConfigureAwait(false);
                    blocks.Add(EffectBlockStore.Deserialize(content, EffectLibraryManifestStore.EntryIdentity(name, EffectBlockStore.EXTENSION)));
                }
            }
            var exports = ImmutableArray.CreateBuilder<VideoExportPreset>();
            if (!nextManifest.ExportPresets.IsDefault)
            {
                foreach (var name in nextManifest.ExportPresets)
                {
                    var content = await ReadEntryAsync("exports", name, ".aegiexports", VideoExportPresetStore.MAXIMUM_FILE_BYTES,
                        cancellationToken).ConfigureAwait(false);
                    exports.Add(VideoExportPresetStore.DeserializeEntry(content, EffectLibraryManifestStore.EntryIdentity(name, ".aegiexports")));
                }
            }
            var value = new EffectLibrarySnapshot
            {
                Revision = nextManifest.Revision,
                Styles = new() { Presets = styles.ToImmutable() },
                Effects = new() { Presets = effects.ToImmutable() },
                Blocks = blocks.ToImmutable(),
                ExportPresets = new() { Presets = exports.ToImmutable() },
                FontFamilies = await ReadFontFamiliesAsync(nextManifest.FontFamilies, FontDirectoryPath, cancellationToken).ConfigureAwait(false),
                Voices = await ReadVoicesAsync(nextManifest, verifyUnchanged, cancellationToken).ConfigureAwait(false)
            };
            ValidateSnapshot(value);
            cancellationToken.ThrowIfCancellationRequested();
            if (!sameRevision)
            {
                Volatile.Write(ref snapshot, value);
            }
            manifest = nextManifest;
            CleanupUnreferencedEntries();
            return;
        }
        if (manifest is not null || HasManagedData(DirectoryPath))
        {
            throw new InvalidDataException("The initialized effect library is missing its manifest. The legacy library cannot be imported again.");
        }
    }

    /// <summary>Reads the current valid manifest and font bytes without initializing, migrating, cleaning up, or writing any files.</summary>
    public static async Task<ImmutableArray<FontFamilyBundle>> LoadFontFamiliesAsync(string absoluteDirectoryPath,
        string absoluteFontDirectoryPath, CancellationToken cancellationToken = default)
    {
        var directory = AbsolutePath(absoluteDirectoryPath, nameof(absoluteDirectoryPath));
        var fonts = AbsolutePath(absoluteFontDirectoryPath, nameof(absoluteFontDirectoryPath));
        var manifestPath = Path.Combine(directory, "manifest.json");
        for (var attempt = 0; ; attempt++)
        {
            var bytes = await ReadOptionalAsync(manifestPath, EffectLibraryManifestStore.MAXIMUM_FILE_BYTES, cancellationToken).ConfigureAwait(false);
            if (bytes is null)
            {
                if (HasManagedData(directory))
                {
                    throw new InvalidDataException("The effect library contains entries but lacks a valid manifest. The original files were preserved.");
                }
                return [];
            }
            var current = EffectLibraryManifestStore.DeserializeCurrent(bytes);
            if (current is null)
            {
                return [];
            }
            try
            {
                return await ReadFontFamiliesAsync(current.FontFamilies, fonts, cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidDataException) when (attempt < 2)
            {
                var latest = await ReadOptionalAsync(manifestPath, EffectLibraryManifestStore.MAXIMUM_FILE_BYTES, cancellationToken).ConfigureAwait(false);
                if (latest is null || bytes.AsSpan().SequenceEqual(latest))
                {
                    throw;
                }
            }
        }
    }

    private static async Task<ImmutableArray<FontFamilyBundle>> ReadFontFamiliesAsync(ImmutableArray<FontFamilyReference> references,
        string directory, CancellationToken cancellationToken)
    {
        var data = new Dictionary<string, ImmutableArray<byte>>(StringComparer.Ordinal);
        var families = ImmutableArray.CreateBuilder<FontFamilyBundle>();
        foreach (var family in references)
        {
            var files = ImmutableArray.CreateBuilder<EmbeddedSubtitleFont>();
            foreach (var file in family.Files)
            {
                if (!data.TryGetValue(file.Sha256, out var bytes))
                {
                    var path = Path.Combine(directory, PrivateFontFiles.Name(file.Sha256));
                    byte[] raw;
                    try
                    {
                        RejectSymbolicLink(directory);
                        RejectSymbolicLink(path);
                        raw = await PresetFileReader.ReadAsync(path, FontFamilyBundleValidator.MAXIMUM_FONT_BYTES, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
                    {
                        throw new InvalidDataException("The file referenced by the private font manifest is missing.", error);
                    }
                    bytes = System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(raw);
                    data.Add(file.Sha256, bytes);
                }
                files.Add(new(file.FileName, file.Sha256, bytes));
            }
            families.Add(new(family.FamilyName, files.ToImmutable()));
        }
        var result = families.ToImmutable();
        FontFamilyBundleValidator.ValidateLibrary(result);
        return result;
    }

    private async Task<byte[]> ReadEntryAsync(string kind, string name, string extension, int maximumBytes,
        CancellationToken cancellationToken)
    {
        _ = EffectLibraryManifestStore.EntryIdentity(name, extension);
        var path = Path.Combine(DirectoryPath, kind, name);
        byte[] bytes;
        try
        {
            RejectSymbolicLink(Path.Combine(DirectoryPath, kind));
            RejectSymbolicLink(path);
            bytes = await PresetFileReader.ReadAsync(path, maximumBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new InvalidDataException("The entry referenced by the effect library manifest is missing.", error);
        }
        if (!name.AsSpan(33, 64).SequenceEqual(Digest(bytes)))
        {
            throw new InvalidDataException("The content of the effect library entry does not match the SHA-256 in the file name.");
        }
        return bytes;
    }

    private async Task CommitAsync(EffectLibrarySnapshot value, Action? beforeCommit, CancellationToken cancellationToken,
        bool completeVoiceMigration = false)
    {
        ValidateSnapshot(value);
        cancellationToken.ThrowIfCancellationRequested();
        var entries = new Dictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal);
        var styleNames = ImmutableArray.CreateBuilder<string>();
        foreach (var preset in value.Styles.Presets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bytes = SubtitleStylePresetMetadataStore.Serialize(new() { Presets = [preset] });
            var name = $"{preset.Id:N}-{Digest(bytes)}.json";
            styleNames.Add(name);
            entries.Add(Path.Combine("styles", name), bytes);
        }
        var effectNames = ImmutableArray.CreateBuilder<string>();
        foreach (var preset in value.Effects.Presets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bytes = EffectScriptPresetStore.SerializePreset(preset);
            var name = $"{preset.Id:N}-{Digest(bytes)}.aegieffect";
            effectNames.Add(name);
            entries.Add(Path.Combine("effects", name), bytes);
        }
        var blockNames = ImmutableArray.CreateBuilder<string>();
        foreach (var block in value.Blocks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bytes = EffectBlockStore.Serialize(block);
            var name = $"{block.Id:N}-{Digest(bytes)}{EffectBlockStore.EXTENSION}";
            blockNames.Add(name);
            entries.Add(Path.Combine("blocks", name), bytes);
        }
        var exportNames = ImmutableArray.CreateBuilder<string>();
        foreach (var preset in value.ExportPresets.Presets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bytes = VideoExportPresetStore.Serialize(new() { Presets = [preset] });
            var name = $"{preset.Id:N}-{Digest(bytes)}.aegiexports";
            exportNames.Add(name);
            entries.Add(Path.Combine("exports", name), bytes);
        }
        var audio = SpeakerVoiceContent.CollectAudio(value.Voices);
        var legacyVoicesMigrated = completeVoiceMigration || manifest?.LegacyVoicesMigrated == true;
        var writeOrigins = SpeakerVoiceContent.HasOrigins(value.Voices);
        var writeBlocks = blockNames.Count > 0;
        var writeModels = writeBlocks || manifest?.Version >= 6 ||
            value.Voices.Any(voice => !voice.Models.IsDefaultOrEmpty || voice.LastModelVersion > 0);
        var writeExports = writeModels || writeOrigins || manifest?.Version >= 4 || exportNames.Count > 0;
        var writeVoiceManifest = writeExports || legacyVoicesMigrated || !value.Voices.IsEmpty;
        var nextManifest = new EffectLibraryManifest
        {
            Version = writeBlocks ? 7 : writeModels ? 6 : writeOrigins ? 5 : writeExports ? 4 : writeVoiceManifest ? 3 : 2,
            Revision = Guid.NewGuid(),
            Styles = styleNames.ToImmutable(),
            Effects = effectNames.ToImmutable(),
            Blocks = writeBlocks ? blockNames.ToImmutable() : default,
            ExportPresets = writeExports ? exportNames.ToImmutable() : default,
            FontFamilies = PrivateFontFiles.References(value.FontFamilies),
            Voices = writeVoiceManifest ? SpeakerVoiceContent.References(value.Voices, writeModels) : default,
            LegacyVoicesMigrated = legacyVoicesMigrated
        };
        if (manifest is not null && SameEntries(manifest, nextManifest) ||
            manifest is null && nextManifest.Version == 2 && nextManifest.Styles.IsEmpty && nextManifest.Effects.IsEmpty && nextManifest.FontFamilies.IsEmpty)
        {
            return;
        }
        AddVoiceEntries(audio, entries);
        AddModelEntries(value.Voices, entries);
        var committedVoices = SpeakerVoiceContent.ShareAudio(value.Voices, audio);
        var fontEntries = value.FontFamilies.SelectMany(family => family.Files)
            .DistinctBy(file => file.Sha256).ToDictionary(file => PrivateFontFiles.Name(file.Sha256), file => file.Data.AsMemory(), StringComparer.Ordinal);
        if (fontEntries.Count > 0)
        {
            Directory.CreateDirectory(FontDirectoryPath);
            RejectSymbolicLink(FontDirectoryPath);
        }
        Directory.CreateDirectory(DirectoryPath);
        var staging = Path.Combine(DirectoryPath, $".staging-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        var published = new List<string>();
        var committed = false;
        try
        {
            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var destination = Path.Combine(DirectoryPath, entry.Key);
                if (File.Exists(destination))
                {
                    RejectSymbolicLink(destination);
                    var existing = await PresetFileReader.ReadAsync(destination, entry.Value.Length, cancellationToken).ConfigureAwait(false);
                    if (!existing.AsSpan().SequenceEqual(entry.Value.Span))
                    {
                        throw new InvalidDataException("An existing immutable effect library entry has invalid contents. The original file was preserved.");
                    }
                    continue;
                }
                var temporary = Path.Combine(staging, entry.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(temporary)!);
                await WriteNewAsync(temporary, entry.Value, cancellationToken).ConfigureAwait(false);
            }
            foreach (var font in fontEntries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var destination = Path.Combine(FontDirectoryPath, font.Key);
                if (File.Exists(destination))
                {
                    RejectSymbolicLink(destination);
                    var existing = await PresetFileReader.ReadAsync(destination, font.Value.Length, cancellationToken).ConfigureAwait(false);
                    if (!existing.AsSpan().SequenceEqual(font.Value.Span))
                    {
                        throw new InvalidDataException("The private font file contents do not match the SHA-256 digest. The original file was preserved.");
                    }
                    continue;
                }
                var temporary = Path.Combine(FontDirectoryPath, $".{font.Key}.{Guid.NewGuid():N}.tmp");
                try
                {
                    await WriteNewAsync(temporary, font.Value, cancellationToken).ConfigureAwait(false);
                    File.Move(temporary, destination);
                    published.Add(destination);
                }
                finally
                {
                    File.Delete(temporary);
                }
            }
            var manifestTemporary = Path.Combine(staging, "manifest.json");
            await WriteNewAsync(manifestTemporary, EffectLibraryManifestStore.Serialize(nextManifest), cancellationToken).ConfigureAwait(false);
            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var temporary = Path.Combine(staging, entry.Key);
                if (!File.Exists(temporary))
                {
                    continue;
                }
                var destination = Path.Combine(DirectoryPath, entry.Key);
                var parent = Path.GetDirectoryName(destination)!;
                Directory.CreateDirectory(parent);
                RejectSymbolicLink(parent);
                File.Move(temporary, destination);
                published.Add(destination);
            }
            cancellationToken.ThrowIfCancellationRequested();
            beforeCommit?.Invoke();
            File.Move(manifestTemporary, ManifestPath, true);
            committed = true;
            manifest = nextManifest;
            Volatile.Write(ref snapshot, value with { Revision = nextManifest.Revision, Voices = committedVoices });
            CleanupUnreferencedEntries();
        }
        finally
        {
            if (!committed)
            {
                foreach (var path in published)
                {
                    TryMaintenance(() => File.Delete(path));
                }
            }
            TryMaintenance(() =>
            {
                if (Directory.Exists(staging))
                {
                    Directory.Delete(staging, true);
                }
            });
        }
    }

    private static void ValidateSnapshot(EffectLibrarySnapshot value)
    {
        _ = SubtitleStylePresetMetadataStore.Serialize(value.Styles);
        _ = EffectScriptPresetStore.Serialize(value.Effects);
        EffectBlockStore.ValidateCollection(value.Blocks);
        VideoExportPresetValidator.Validate(value.ExportPresets);
        FontFamilyBundleValidator.ValidateLibrary(value.FontFamilies);
    }

    private static async Task WriteNewAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            65536, FileOptions.Asynchronous | FileOptions.WriteThrough);
        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Flush(true);
    }

    private static async Task<byte[]?> ReadOptionalAsync(string path, int maximumBytes, CancellationToken cancellationToken)
    {
        try
        {
            RejectSymbolicLink(path);
            return await PresetFileReader.ReadAsync(path, maximumBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private void CleanupUnreferencedEntries()
    {
        if (manifest is null)
        {
            return;
        }
        CleanupDirectory("styles", ".json", manifest.Styles);
        var activeFonts = manifest.FontFamilies.SelectMany(family => family.Files).Select(file => PrivateFontFiles.Name(file.Sha256))
            .ToHashSet(StringComparer.Ordinal);
        if (Directory.Exists(FontDirectoryPath))
        {
            TryMaintenance(() =>
            {
                RejectSymbolicLink(FontDirectoryPath);
                foreach (var path in Directory.EnumerateFiles(FontDirectoryPath, "*.font"))
                {
                    if (!activeFonts.Contains(Path.GetFileName(path)))
                    {
                        TryMaintenance(() => File.Delete(path));
                    }
                }
            });
        }
        CleanupDirectory("effects", ".aegieffect", manifest.Effects);
        CleanupDirectory("blocks", EffectBlockStore.EXTENSION, manifest.Blocks.IsDefault ? [] : manifest.Blocks);
        if (!manifest.ExportPresets.IsDefault)
        {
            CleanupDirectory("exports", ".aegiexports", manifest.ExportPresets);
        }
        var activeVoices = manifest.Voices.IsDefault
            ? []
            : manifest.Voices.SelectMany(voice => voice.Samples).Select(sample => SpeakerVoiceContent.FileName(sample.Sha256)).ToImmutableArray();
        CleanupDirectory(SpeakerVoiceContent.AUDIO_DIRECTORY, SpeakerVoiceContent.WAV_EXTENSION, activeVoices);
        if (manifest.Version >= 6)
        {
            var activeModels = manifest.Voices.SelectMany(voice => voice.Models)
                .Select(model => SpeakerVoiceModelStore.FileName(model.Sha256)).ToImmutableArray();
            CleanupDirectory(SpeakerVoiceModelStore.DIRECTORY, SpeakerVoiceModelStore.EXTENSION, activeModels);
        }
        TryMaintenance(() =>
        {
            foreach (var directory in Directory.EnumerateDirectories(DirectoryPath, ".staging-*", SearchOption.TopDirectoryOnly))
            {
                Directory.Delete(directory, true);
            }
        });
    }

    private void CleanupDirectory(string kind, string extension, ImmutableArray<string> referenced)
    {
        var directory = Path.Combine(DirectoryPath, kind);
        if (!Directory.Exists(directory))
        {
            return;
        }
        var active = referenced.ToHashSet(StringComparer.Ordinal);
        TryMaintenance(() =>
        {
            RejectSymbolicLink(directory);
            foreach (var path in Directory.EnumerateFiles(directory, "*" + extension, SearchOption.TopDirectoryOnly))
            {
                if (!active.Contains(Path.GetFileName(path)))
                {
                    File.Delete(path);
                }
            }
        });
    }

    private static bool HasManagedData(string directory)
    {
        return Directory.Exists(Path.Combine(directory, "legacy")) && Directory.EnumerateFiles(Path.Combine(directory, "legacy")).Any() ||
            Directory.Exists(Path.Combine(directory, "styles")) && Directory.EnumerateFiles(Path.Combine(directory, "styles")).Any() ||
            Directory.Exists(Path.Combine(directory, "effects")) && Directory.EnumerateFiles(Path.Combine(directory, "effects"), "*.aegieffect").Any() ||
            Directory.Exists(Path.Combine(directory, "blocks")) && Directory.EnumerateFiles(Path.Combine(directory, "blocks"), "*" + EffectBlockStore.EXTENSION).Any() ||
            Directory.Exists(Path.Combine(directory, "exports")) && Directory.EnumerateFiles(Path.Combine(directory, "exports"), "*.aegiexports").Any() ||
            Directory.Exists(Path.Combine(directory, SpeakerVoiceModelStore.DIRECTORY)) &&
            Directory.EnumerateFiles(Path.Combine(directory, SpeakerVoiceModelStore.DIRECTORY), "*.aevm").Any() ||
            Directory.Exists(Path.Combine(directory, SpeakerVoiceContent.AUDIO_DIRECTORY)) &&
            Directory.EnumerateFiles(Path.Combine(directory, SpeakerVoiceContent.AUDIO_DIRECTORY), "*.wav").Any();
    }

    private void TryMaintenance(Action action)
    {
        try
        {
            action();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            lock (lifetime)
            {
                maintenanceErrors = maintenanceErrors.Add(error);
            }
        }
    }

    private bool IsWithinDirectory(string path)
    {
        var root = EffectLibraryPath.ResolvePhysicalPath(DirectoryPath);
        var destination = EffectLibraryPath.ResolvePhysicalPath(path);
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        return string.Equals(destination, root, comparison) || destination.StartsWith(prefix, comparison);
    }

    private bool IsWithinFontDirectory(string path)
    {
        var root = EffectLibraryPath.ResolvePhysicalPath(FontDirectoryPath);
        var destination = EffectLibraryPath.ResolvePhysicalPath(path);
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        return string.Equals(destination, root, comparison) || destination.StartsWith(prefix, comparison);
    }

    private static bool SameEntries(EffectLibraryManifest first, EffectLibraryManifest second)
    {
        return first.Version == second.Version && first.LegacyVoicesMigrated == second.LegacyVoicesMigrated &&
            SpeakerVoiceContent.SameReferences(first.Voices, second.Voices) &&
            (first.Version < 4 || first.ExportPresets.SequenceEqual(second.ExportPresets)) &&
            (first.Version < 7 || first.Blocks.SequenceEqual(second.Blocks)) &&
            first.Styles.SequenceEqual(second.Styles) && first.Effects.SequenceEqual(second.Effects) &&
            first.FontFamilies.Select(family => family.FamilyName + ":" + string.Join(",", family.Files.Select(file => file.Sha256)))
                .SequenceEqual(second.FontFamilies.Select(family => family.FamilyName + ":" + string.Join(",", family.Files.Select(file => file.Sha256))), StringComparer.Ordinal);
    }

    private static string AbsolutePath(string path, string parameter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path, parameter);
        if (!Path.IsPathFullyQualified(path))
        {
            throw new ArgumentException("The effect library path must be an absolute local path.", parameter);
        }
        return Path.GetFullPath(path);
    }

    private static string Digest(byte[] bytes)
    {
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    private static void RejectSymbolicLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidDataException("Effect library entries and manifests cannot be symbolic links.");
        }
    }
}
