using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using AegiNext.Application.Speakers;
using AegiNext.Core.Projects;

namespace AegiNext.Application.Presets;

public sealed partial class EffectLibraryRepository
{
    /// <summary>Verifies and copies the legacy voice library. Committing the manifest completes the migration, and the original directory remains available as a backup.</summary>
    public Task MigrateLegacyVoicesAsync(string legacyDirectory, CancellationToken cancellationToken = default)
    {
        var directory = AbsolutePath(legacyDirectory, nameof(legacyDirectory));
        return ExecuteAsync(async () =>
        {
            await ReadAsync(cancellationToken).ConfigureAwait(false);
            if (manifest?.LegacyVoicesMigrated == true || !Directory.Exists(directory))
            {
                return;
            }

            RejectSymbolicLink(directory);
            var legacyLockPath = Path.Combine(directory, "library.lock");
            if (new FileInfo(legacyLockPath).LinkTarget is not null)
            {
                throw new InvalidDataException("The legacy voice library lock cannot be a symbolic link.");
            }
            using var lease = await EffectLibraryFileLease.AcquireAsync(legacyLockPath, cancellationToken).ConfigureAwait(false);
            var current = Snapshot;
            var migrated = await ReadLegacyVoicesAsync(directory, cancellationToken).ConfigureAwait(false);
            var voices = current.Voices;
            foreach (var voice in migrated)
            {
                var existing = voices.FirstOrDefault(item => item.Speaker.Id == voice.Speaker.Id);
                voices = existing is null
                    ? voices.Add(voice)
                    : voices.Replace(existing, existing with
                    {
                        Samples = existing.Samples.Concat(voice.Samples).DistinctBy(sample => sample.Sha256).ToImmutableArray()
                    });
            }
            await CommitAsync(current with { Voices = voices }, null, cancellationToken, completeVoiceMigration: true).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>Atomically creates an empty voice profile with the first available name in its default-name sequence.</summary>
    public async Task<ProjectSpeaker> CreateVoiceAsync(ProjectSpeaker speaker, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(speaker);
        speaker = speaker with { Name = speaker.Name?.Trim() ?? string.Empty };
        speaker.Validate();
        var created = speaker;
        await UpdateContentAsync(snapshot =>
        {
            if (snapshot.Voices.Any(voice => voice.Speaker.Id == speaker.Id))
            {
                throw new InvalidOperationException("A character with this ID already exists in the voice library.");
            }
            var names = snapshot.Voices.Select(voice => voice.Speaker.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var name = speaker.Name;
            for (var number = 2; names.Contains(name); number++)
            {
                var suffix = " " + number.ToString(CultureInfo.InvariantCulture);
                var length = Math.Min(speaker.Name.Length, 128 - suffix.Length);
                if (char.IsHighSurrogate(speaker.Name[length - 1]))
                {
                    length--;
                }
                name = speaker.Name[..length] + suffix;
            }
            created = speaker with { Name = name };
            return snapshot with { Voices = snapshot.Voices.Add(new(created, [])) };
        }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return created;
    }

    /// <summary>Atomically creates an empty character with the specified name. Returns null if a character with that name already exists.</summary>
    public async Task<ProjectSpeaker?> TryCreateNamedVoiceAsync(ProjectSpeaker speaker, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(speaker);
        speaker = speaker with { Name = speaker.Name?.Trim() ?? string.Empty };
        speaker.Validate();
        var name = speaker.Name.Normalize();
        var created = false;
        await UpdateContentAsync(snapshot =>
        {
            if (snapshot.Voices.Any(voice => voice.Speaker.Id == speaker.Id))
            {
                throw new InvalidOperationException("A character with this ID already exists in the voice library.");
            }
            if (snapshot.Voices.Any(voice =>
                    string.Equals(voice.Speaker.Name.Trim().Normalize(), name, StringComparison.OrdinalIgnoreCase)))
            {
                return snapshot;
            }
            created = true;
            return snapshot with { Voices = snapshot.Voices.Add(new(speaker, [])) };
        }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return created ? speaker : null;
    }

    /// <summary>Changes the library name in place, leaving the profile ID, color and recordings intact.</summary>
    public Task RenameVoiceAsync(Guid speakerId, string name, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        var requested = name.Trim();
        return UpdateVoiceSpeakerAsync(speakerId, speaker => speaker with { Name = requested }, cancellationToken);
    }

    /// <summary>Updates the library character's opaque sRGB display color.</summary>
    public Task SetVoiceColorAsync(Guid speakerId, string color, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(color);
        return UpdateVoiceSpeakerAsync(speakerId, speaker => speaker with { Color = color }, cancellationToken);
    }

    private Task UpdateVoiceSpeakerAsync(Guid speakerId, Func<ProjectSpeaker, ProjectSpeaker> update,
        CancellationToken cancellationToken)
    {
        return UpdateContentAsync(snapshot =>
        {
            var existing = snapshot.Voices.FirstOrDefault(voice => voice.Speaker.Id == speakerId)
                ?? throw new InvalidOperationException("The character has been removed from the voice library. Refresh the library and try again.");
            var speaker = update(existing.Speaker);
            if (speaker == existing.Speaker)
            {
                return snapshot;
            }
            speaker.Validate();
            return snapshot with { Voices = snapshot.Voices.Replace(existing, existing with { Speaker = speaker }) };
        }, cancellationToken: cancellationToken);
    }

    /// <summary>Atomically registers a normalized WAV file. When an existing character is specified, its current identity and display information take precedence.</summary>
    public Task<ProjectSpeaker> RegisterVoiceSampleAsync(ProjectSpeaker speaker, string wavPath,
        bool requireExisting = false, CancellationToken cancellationToken = default) =>
        RegisterVoiceSampleAsync(speaker, wavPath, null, requireExisting, cancellationToken);

    /// <summary>Registers a normalized WAV with its source description, independent of the original media file.</summary>
    public async Task<ProjectSpeaker> RegisterVoiceSampleAsync(ProjectSpeaker speaker, string wavPath,
        SpeakerVoiceOrigin? origin, bool requireExisting = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(speaker);
        speaker.Validate();
        var sample = await ReadVoiceClipAsync(wavPath, DateTimeOffset.UtcNow, origin, cancellationToken).ConfigureAwait(false);
        var registered = speaker;
        await UpdateContentAsync(snapshot =>
        {
            var existing = snapshot.Voices.FirstOrDefault(item => item.Speaker.Id == speaker.Id);
            if (existing is null)
            {
                if (requireExisting)
                {
                    throw new InvalidOperationException("The character has been removed from the voice library. Refresh the library and try again.");
                }
                return snapshot with { Voices = snapshot.Voices.Add(new(speaker, [sample])) };
            }
            registered = existing.Speaker;
            if (existing.Samples.Any(item => item.Sha256 == sample.Sha256))
            {
                return snapshot;
            }
            var updated = existing with { Samples = existing.Samples.Add(sample) };
            return snapshot with { Voices = snapshot.Voices.Replace(existing, updated) };
        }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return registered;
    }

    /// <summary>Removes the specified personal character and all of their voice samples. The speaker information saved in the project remains intact.</summary>
    public Task RemoveVoiceAsync(Guid speakerId, CancellationToken cancellationToken = default) =>
        UpdateContentAsync(snapshot => snapshot with
        {
            Voices = snapshot.Voices.RemoveAll(item => item.Speaker.Id == speakerId)
        }, cancellationToken: cancellationToken);

    /// <summary>Removes a single recording by content ID and keeps the library profile if it becomes empty.</summary>
    public Task RemoveVoiceSampleAsync(Guid speakerId, string sha256, CancellationToken cancellationToken = default)
    {
        _ = SpeakerVoiceContent.FileName(sha256);
        return UpdateContentAsync(snapshot =>
        {
            var voice = snapshot.Voices.FirstOrDefault(item => item.Speaker.Id == speakerId);
            if (voice is null)
            {
                return snapshot;
            }
            var samples = voice.Samples.RemoveAll(sample => sample.Sha256 == sha256);
            if (samples.Length == voice.Samples.Length)
            {
                return snapshot;
            }
            return snapshot with
            {
                Voices = snapshot.Voices.Replace(voice, voice with { Samples = samples })
            };
        }, cancellationToken: cancellationToken);
    }

    /// <summary>Write a reference recording for the analysis task from the same committed snapshot.</summary>
    public async Task<IReadOnlyList<SpeakerVoiceSample>> CaptureVoiceSamplesAsync(string destination, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        var voices = Snapshot.Voices;
        if (voices.All(voice => voice.Samples.IsEmpty))
        {
            return [];
        }
        Directory.CreateDirectory(destination);
        var captured = new List<SpeakerVoiceSample>();
        try
        {
            foreach (var voice in voices)
            {
                foreach (var sample in voice.Samples)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var path = Path.Combine(destination, $"{voice.Speaker.Id:N}-{sample.Sha256}.wav");
                    await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true);
                    captured.Add(new(voice.Speaker, path) { Sha256 = sample.Sha256 });
                    await stream.WriteAsync(sample.WavData.AsMemory(), cancellationToken).ConfigureAwait(false);
                }
            }
            return captured;
        }
        catch
        {
            foreach (var sample in captured)
            {
                TryMaintenance(() => File.Delete(sample.AudioPath));
            }
            throw;
        }
    }

    private async Task<ImmutableArray<SpeakerVoiceProfile>> ReadVoicesAsync(EffectLibraryManifest next, bool verifyUnchanged,
        CancellationToken cancellationToken)
    {
        if (next.Voices.IsDefaultOrEmpty)
        {
            return [];
        }
        if (!verifyUnchanged && manifest is not null && SpeakerVoiceContent.SameReferences(manifest.Voices, next.Voices))
        {
            return Snapshot.Voices;
        }

        var root = Path.Combine(DirectoryPath, SpeakerVoiceContent.AUDIO_DIRECTORY);
        if (Directory.Exists(root))
        {
            RejectSymbolicLink(root);
        }
        var voices = ImmutableArray.CreateBuilder<SpeakerVoiceProfile>(next.Voices.Length);
        var audio = new Dictionary<string, SpeakerVoiceClip>(StringComparer.Ordinal);
        var models = new Dictionary<string, SpeakerVoiceModel>(StringComparer.Ordinal);
        long bytes = 0;
        foreach (var voice in next.Voices)
        {
            var samples = ImmutableArray.CreateBuilder<SpeakerVoiceClip>(voice.Samples.Length);
            foreach (var reference in voice.Samples)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!audio.TryGetValue(reference.Sha256, out var clip))
                {
                    var path = Path.Combine(root, SpeakerVoiceContent.FileName(reference.Sha256));
                    try
                    {
                        clip = await ReadVoiceClipAsync(path, reference.AddedAtUtc, reference.Origin, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
                    {
                        throw new InvalidDataException("The voice sample WAV file referenced in the effect library manifest is missing.", error);
                    }
                    if (clip.Sha256 != reference.Sha256)
                    {
                        throw new InvalidDataException("The voice sample does not match the SHA-256 digest in the effect library manifest.");
                    }
                    bytes += clip.WavData.Length;
                    SpeakerVoiceContent.RequireBudget(bytes);
                    audio.Add(reference.Sha256, clip);
                }
                samples.Add(clip.WithMetadata(reference.AddedAtUtc, reference.Origin));
            }
            voices.Add(new(voice.Speaker, samples.MoveToImmutable())
            {
                Models = await ReadModelsAsync(voice, models, cancellationToken).ConfigureAwait(false),
                ActiveModelId = voice.ActiveModelId,
                LastModelVersion = voice.LastModelVersion
            });
        }
        return voices.MoveToImmutable();
    }

    private void AddVoiceEntries(Dictionary<string, SpeakerVoiceClip> audio, Dictionary<string, ReadOnlyMemory<byte>> entries)
    {
        if (audio.Count == 0)
        {
            return;
        }
        var root = Path.Combine(DirectoryPath, SpeakerVoiceContent.AUDIO_DIRECTORY);
        if (Directory.Exists(root))
        {
            RejectSymbolicLink(root);
        }
        var previous = Snapshot.Voices.SelectMany(voice => voice.Samples).Select(clip => clip.Sha256).ToHashSet(StringComparer.Ordinal);
        foreach (var (sha256, sample) in audio)
        {
            var name = SpeakerVoiceContent.FileName(sha256);
            var path = Path.Combine(root, name);
            if (previous.Contains(sha256) && File.Exists(path))
            {
                RejectSymbolicLink(path);
                continue;
            }
            entries.Add(Path.Combine(SpeakerVoiceContent.AUDIO_DIRECTORY, name), sample.WavData.AsMemory());
        }
    }

    private static async Task<ImmutableArray<SpeakerVoiceProfile>> ReadLegacyVoicesAsync(string directory, CancellationToken cancellationToken)
    {
        var voices = ImmutableArray.CreateBuilder<SpeakerVoiceProfile>();
        var audio = new Dictionary<string, SpeakerVoiceClip>(StringComparer.Ordinal);
        long bytes = 0;
        foreach (var path in Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Guid.TryParseExact(Path.GetFileName(path), "N", out var id))
            {
                continue;
            }
            RejectSymbolicLink(path);
            var metadataPath = Path.Combine(path, "profile.json");
            RejectSymbolicLink(metadataPath);
            var metadata = await PresetFileReader.ReadAsync(metadataPath, 64 * 1024, cancellationToken).ConfigureAwait(false);
            var speaker = ReadLegacySpeaker(metadata, id);
            var samples = ImmutableArray.CreateBuilder<SpeakerVoiceClip>();
            foreach (var wavPath in Directory.EnumerateFiles(path, "*.wav").Order(StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var added = new DateTimeOffset(File.GetLastWriteTimeUtc(wavPath));
                var clip = await ReadVoiceClipAsync(wavPath, added, null, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(Path.GetFileNameWithoutExtension(wavPath), clip.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("The SHA-256 in the old voice sample file name does not match the content.");
                }
                if (audio.TryGetValue(clip.Sha256, out var shared))
                {
                    clip = shared.WithMetadata(added, null);
                }
                else
                {
                    bytes += clip.WavData.Length;
                    SpeakerVoiceContent.RequireBudget(bytes);
                    audio.Add(clip.Sha256, clip);
                }
                samples.Add(clip);
            }
            if (samples.Count == 0)
            {
                throw new InvalidDataException("A character in the legacy voice library has no voice samples.");
            }
            voices.Add(new(speaker, samples.ToImmutable().DistinctBy(sample => sample.Sha256).ToImmutableArray()));
        }
        return voices.ToImmutable();
    }

    private static ProjectSpeaker ReadLegacySpeaker(byte[] metadata, Guid id)
    {
        try
        {
            var speaker = JsonSerializer.Deserialize(metadata, AegiNextPersistenceContext.Default.ProjectSpeaker);
            if (speaker is null || speaker.Id != id)
            {
                throw new InvalidDataException("The legacy voice library character ID does not match the directory ID.");
            }
            speaker.Validate();
            return speaker;
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("The legacy voice library character data is invalid.", error);
        }
    }

    private static async Task<SpeakerVoiceClip> ReadVoiceClipAsync(string path, DateTimeOffset addedAt,
        SpeakerVoiceOrigin? origin, CancellationToken cancellationToken)
    {
        RejectSymbolicLink(path);
        var bytes = await PresetFileReader.ReadAsync(path, SpeakerVoicePcm.MAXIMUM_FILE_BYTES, cancellationToken).ConfigureAwait(false);
        return new(ImmutableCollectionsMarshal.AsImmutableArray(bytes), addedAt, origin);
    }
}
