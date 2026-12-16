using System.Collections.Immutable;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using AegiNext.Application.Presets;
using AegiNext.Application.Speakers;
using AegiNext.Core.Effects;
using AegiNext.Core.Presets;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Export.Presets;

namespace AegiNext.Application.Tests.Presets;

public sealed class EffectLibraryVoiceTests
{
    private static readonly DateTimeOffset addedAt = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SharedAudioRetainsEachRolesOwnOriginAfterReloadAndExchange(bool includeExportPreset)
    {
        using var directory = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        var source = Path.Combine(directory.Path, "normalized.wav");
        await File.WriteAllBytesAsync(source, Wav(13));
        SpeakerVoiceOrigin?[] origins =
        [
            new(SpeakerVoiceOriginKind.RANGE, "第 03 话.mkv", new(1, 3), new(10, 3)),
            new(SpeakerVoiceOriginKind.UTTERANCE, "第 04 话.mkv", new(200), new(203)),
            new(SpeakerVoiceOriginKind.FILE, "recording.wav"),
            null
        ];
        foreach (var origin in origins)
        {
            var role = new ProjectSpeaker { Name = origin?.FileName ?? "Legacy" };
            await repository.RegisterVoiceSampleAsync(role, source, origin);
        }
        Assert.Single(Directory.GetFiles(Path.Combine(repository.DirectoryPath, "voices"), "*.wav"));
        var preset = new VideoExportPreset(Guid.NewGuid(), "Video", new());
        if (includeExportPreset)
        {
            using var exports = new VideoExportPresetLibrary(repository);
            await exports.UpsertAsync(preset);
        }
        using var reopened = new EffectLibraryRepository(repository.DirectoryPath);
        await reopened.LoadAsync();
        var voices = reopened.Snapshot.Voices;
        Assert.Equal(origins, voices.Select(voice => Assert.Single(voice.Samples).Origin));
        Assert.Equal(includeExportPreset, reopened.Snapshot.ExportPresets.Presets.Contains(preset));

        var transfer = Transfer(reopened);
        var path = Path.Combine(directory.Path, "voices.aegilibrary");
        await transfer.ExportAllPackageAsync(path, includeFonts: false);
        var single = Path.Combine(directory.Path, "role.aegivoice");
        await transfer.ExportVoiceAsync(voices[1], single);
        using var received = new EffectLibraryRepository(Path.Combine(directory.Path, "received"));
        var import = Transfer(received);
        var preview = await import.AnalyzeImportAsync([path, single]);
        Assert.Single(preview.Rows, row => row.Status == EffectLibraryImportStatus.IDENTICAL);
        await import.CommitImportAsync(preview, new Dictionary<int, EffectLibraryImportDecision>());
        Assert.Equal(origins, received.Snapshot.Voices.Select(voice => Assert.Single(voice.Samples).Origin));
        Assert.Equal(includeExportPreset, received.Snapshot.ExportPresets.Presets.Contains(preset));
        Assert.Single(Directory.GetFiles(Path.Combine(received.DirectoryPath, "voices"), "*.wav"));
    }

    [Fact]
    public async Task InvalidOriginsCannotPublishPathsOrIncompleteRanges()
    {
        using var directory = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        var source = Path.Combine(directory.Path, "sample.wav");
        await File.WriteAllBytesAsync(source, Wav(2));
        var role = new ProjectSpeaker { Name = "Existing" };
        var range = new SpeakerVoiceOrigin(SpeakerVoiceOriginKind.RANGE, "episode.mkv", new(1), new(4));
        SpeakerVoiceOrigin[] invalid =
        [
            range with { FileName = "/private/episode.mkv" },
            range with { FileName = @"C:\private\episode.mkv" },
            range with { Kind = SpeakerVoiceOriginKind.FILE },
            range with { Start = null },
            range with { Start = new(-1) },
            range with { End = range.Start },
            range with { End = new(32) }
        ];
        foreach (var origin in invalid)
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => repository.RegisterVoiceSampleAsync(role, source, origin));
        }
        Assert.False(File.Exists(repository.ManifestPath));
    }

    [Fact]
    public async Task FailedLegacyMigrationRetriesAfterRepairAndNeverRevivesDeletedRoles()
    {
        using var directory = new TemporaryProjectDirectory();
        var legacy = Path.Combine(directory.Path, "speakers");
        var library = new SpeakerVoiceLibrary(legacy);
        var original = new ProjectSpeaker { Name = "Legacy", Color = "#123456" };
        var source = Path.Combine(directory.Path, "original.wav");
        var bytes = Wav(5);
        await File.WriteAllBytesAsync(source, bytes);
        await library.RegisterAsync(original, source);
        var legacyWav = Assert.Single(Directory.GetFiles(legacy, "*.wav", SearchOption.AllDirectories));
        await File.WriteAllBytesAsync(legacyWav, Wav(9));
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        var newRole = new ProjectSpeaker { Name = "New" };
        await repository.RegisterVoiceSampleAsync(newRole, source);
        var before = repository.Snapshot;

        await Assert.ThrowsAsync<InvalidDataException>(() => repository.MigrateLegacyVoicesAsync(legacy));

        Assert.Same(before, repository.Snapshot);
        Assert.Equal(Wav(9), await File.ReadAllBytesAsync(legacyWav));
        await File.WriteAllBytesAsync(legacyWav, bytes);
        File.SetLastWriteTimeUtc(legacyWav, addedAt.UtcDateTime);
        await repository.MigrateLegacyVoicesAsync(legacy);
        var migrated = Assert.Single(repository.Snapshot.Voices, voice => voice.Speaker.Id == original.Id);
        Assert.Equal(original, migrated.Speaker);
        var sample = Assert.Single(migrated.Samples);
        Assert.Equal(addedAt, sample.AddedAtUtc);
        Assert.Equal(new MediaTime(3), sample.Duration);
        Assert.Equal(bytes, sample.WavData.ToArray());
        Assert.Single(Directory.GetFiles(Path.Combine(repository.DirectoryPath, "voices"), "*.wav"));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(legacyWav));

        await repository.RemoveVoiceAsync(original.Id);
        await repository.RemoveVoiceAsync(newRole.Id);
        using var reopened = new EffectLibraryRepository(repository.DirectoryPath);
        await reopened.MigrateLegacyVoicesAsync(legacy);
        Assert.Empty(reopened.Snapshot.Voices);
        Assert.True(File.Exists(legacyWav));
        Assert.Empty(Directory.GetFiles(Path.Combine(repository.DirectoryPath, "voices"), "*.wav"));
    }

    [Fact]
    public async Task LastSampleRemovalPreservesTheRoleAndRegistrationCannotReviveADeletedRole()
    {
        using var directory = new TemporaryProjectDirectory();
        using var first = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        using var second = new EffectLibraryRepository(first.DirectoryPath);
        var role = new ProjectSpeaker { Name = "Shared" };
        var firstPath = Path.Combine(directory.Path, "first.wav");
        var secondPath = Path.Combine(directory.Path, "second.wav");
        await File.WriteAllBytesAsync(firstPath, Wav(2));
        await File.WriteAllBytesAsync(secondPath, Wav(3));
        await first.RegisterVoiceSampleAsync(role, firstPath);
        Assert.Equal(role, await second.RegisterVoiceSampleAsync(role with { Name = "Discarded draft" }, secondPath, requireExisting: true));
        var samples = Assert.Single(second.Snapshot.Voices).Samples;
        var captured = await first.CaptureVoiceSamplesAsync(Path.Combine(directory.Path, "analysis"));
        Assert.Equal(2, captured.Count);

        await first.RemoveVoiceSampleAsync(role.Id, samples[0].Sha256);
        await second.RemoveVoiceSampleAsync(role.Id, samples[1].Sha256);
        var empty = Assert.Single(second.Snapshot.Voices);
        Assert.Equal(role, empty.Speaker);
        Assert.Empty(empty.Samples);
        Assert.Empty(Directory.GetFiles(Path.Combine(first.DirectoryPath, "voices"), "*.wav"));
        await first.RegisterVoiceSampleAsync(role, secondPath, requireExisting: true);
        Assert.Equal(samples[1].Sha256, Assert.Single(Assert.Single(first.Snapshot.Voices).Samples).Sha256);
        await second.RemoveVoiceAsync(role.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => first.RegisterVoiceSampleAsync(role, firstPath, requireExisting: true));
        Assert.Empty(first.Snapshot.Voices);
        Assert.All(captured, sample => Assert.True(File.Exists(sample.AudioPath)));
    }

    [Fact]
    public async Task ConcurrentDefaultNamesAreAllocatedInsideTheCommitAndRenamePreservesVoiceIdentity()
    {
        using var directory = new TemporaryProjectDirectory();
        using var first = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        using var second = new EffectLibraryRepository(first.DirectoryPath);
        await first.CreateVoiceAsync(new() { Name = "新角色" });
        var created = await Task.WhenAll(first.CreateVoiceAsync(new() { Name = "新角色" }),
            second.CreateVoiceAsync(new() { Name = "新角色" }));
        Assert.Equal(["新角色 2", "新角色 3"], created.Select(speaker => speaker.Name).Order(StringComparer.Ordinal));
        await first.LoadAsync();
        Assert.Equal(3, first.Snapshot.Voices.Length);
        Assert.All(first.Snapshot.Voices, role => Assert.Empty(role.Samples));
        Assert.False(Directory.Exists(Path.Combine(first.DirectoryPath, "voices")));

        var role = created[0];
        var source = Path.Combine(directory.Path, "sample.wav");
        await File.WriteAllBytesAsync(source, Wav(11));
        await first.RegisterVoiceSampleAsync(role, source, requireExisting: true);
        var sample = Assert.Single(first.Snapshot.Voices.Single(voice => voice.Speaker.Id == role.Id).Samples);
        await second.RenameVoiceAsync(role.Id, "  New display name  ");
        await first.LoadAsync();
        var renamed = Assert.Single(first.Snapshot.Voices, voice => voice.Speaker.Id == role.Id);
        Assert.Equal(role with { Name = "New display name" }, renamed.Speaker);
        Assert.Equal(sample.Sha256, Assert.Single(renamed.Samples).Sha256);
        Assert.Equal(sample.AddedAtUtc, renamed.Samples[0].AddedAtUtc);
        await Assert.ThrowsAsync<InvalidDataException>(() => second.RenameVoiceAsync(role.Id, " "));
        Assert.Equal("New display name", second.Snapshot.Voices.Single(voice => voice.Speaker.Id == role.Id).Speaker.Name);
    }

    [Fact]
    public async Task ConcurrentNamedCreationCommitsOnlyOneEquivalentName()
    {
        using var directory = new TemporaryProjectDirectory();
        using var first = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        using var second = new EffectLibraryRepository(first.DirectoryPath);
        var candidates = await Task.WhenAll(first.TryCreateNamedVoiceAsync(new() { Name = "Café" }),
            second.TryCreateNamedVoiceAsync(new() { Name = "  CAFE\u0301  " }));

        var created = Assert.Single(candidates.OfType<ProjectSpeaker>());
        Assert.Contains(created.Name, new[] { "Café", "CAFE\u0301" });
        using var reopened = new EffectLibraryRepository(first.DirectoryPath);
        await reopened.LoadAsync();
        var stored = Assert.Single(reopened.Snapshot.Voices);
        Assert.Equal(created, stored.Speaker);
        Assert.Empty(stored.Samples);
        Assert.Null(await reopened.TryCreateNamedVoiceAsync(new() { Name = "café" }));
        Assert.Same(stored, Assert.Single(reopened.Snapshot.Voices));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MetadataOnlyRolesRoundTripAndCannotReplaceExistingSamplesByDefault(bool standalone)
    {
        using var directory = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        var transfer = Transfer(repository);
        var role = await repository.CreateVoiceAsync(new() { Name = "Separate character", Color = "#AA7733" });
        var voice = Assert.Single(repository.Snapshot.Voices);
        var path = Path.Combine(directory.Path, standalone ? "role.aegivoice" : "role.aegilibrary");
        if (standalone)
        {
            await transfer.ExportVoiceAsync(voice, path);
        }
        else
        {
            await transfer.ExportPackageAsync([], [], path, voices: [voice]);
        }
        using (var archive = ZipFile.OpenRead(path))
        {
            var entry = Assert.Single(archive.Entries);
            Assert.Equal("manifest.json", entry.FullName);
            using var manifestStream = entry.Open();
            using var document = JsonDocument.Parse(manifestStream);
            Assert.Empty(document.RootElement.GetProperty("voices")[0].GetProperty("samples").EnumerateArray());
        }
        using var received = new EffectLibraryRepository(Path.Combine(directory.Path, "received"));
        var import = Transfer(received);
        await import.CommitImportAsync(await import.AnalyzeImportAsync([path]), new Dictionary<int, EffectLibraryImportDecision>());
        Assert.Equal(role, Assert.Single(received.Snapshot.Voices).Speaker);
        Assert.Empty(Assert.Single(received.Snapshot.Voices).Samples);
        var source = Path.Combine(directory.Path, "sample.wav");
        await File.WriteAllBytesAsync(source, Wav(12));
        await received.RegisterVoiceSampleAsync(role, source, requireExisting: true);
        var conflict = await import.AnalyzeImportAsync([path]);
        Assert.True(Assert.Single(conflict.Rows).CanReplace);
        await import.CommitImportAsync(conflict, new Dictionary<int, EffectLibraryImportDecision>());
        Assert.Single(Assert.Single(received.Snapshot.Voices).Samples);
        await import.CommitImportAsync(conflict, new Dictionary<int, EffectLibraryImportDecision> { [0] = EffectLibraryImportDecision.REPLACE });
        Assert.Equal(role, Assert.Single(received.Snapshot.Voices).Speaker);
        Assert.Empty(Assert.Single(received.Snapshot.Voices).Samples);
    }

    [Fact]
    public async Task MixedAndStandaloneExportsPreserveFrozenRolesAndDeduplicateAudio()
    {
        using var directory = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        var transfer = Transfer(repository);
        var first = Voice("同名", 14);
        var second = first with { Speaker = first.Speaker with { Id = Guid.NewGuid() } };
        var style = new SubtitleStylePreset(Guid.NewGuid(), "Selected", new SubtitleStyle());
        var effectSource = BuiltinEffectScripts.Get("fade-in").Source.Replace("\"fade-in\"", "\"voice-test-fade\"", StringComparison.Ordinal);
        var effect = new EffectScriptPreset(Guid.NewGuid(), "Selected", effectSource);
        await repository.UpdateAsync(Guid.Empty, snapshot => snapshot with
        {
            Styles = new() { Presets = [style] }, Effects = new() { Presets = [effect] }, Voices = [first, second]
        });
        var frozen = repository.Snapshot;
        await repository.RemoveVoiceAsync(first.Speaker.Id);
        var path = Path.Combine(directory.Path, "full.aegilibrary");
        await transfer.ExportAllPackageAsync(frozen, path, includeFonts: false);
        using (var archive = ZipFile.OpenRead(path))
        {
            Assert.Single(archive.Entries, entry => entry.FullName.EndsWith(".wav", StringComparison.Ordinal));
            using var manifestStream = archive.GetEntry("manifest.json")!.Open();
            using var manifest = JsonDocument.Parse(manifestStream);
            Assert.Equal(3, manifest.RootElement.GetProperty("version").GetInt32());
        }
        var package = await EffectLibraryPackageStore.LoadAsync(path);
        Assert.Equal(style, Assert.Single(package.Styles.Presets));
        Assert.Equal(effect, Assert.Single(package.Effects.Presets));
        Assert.Equal(frozen.Voices.Select(voice => voice.Speaker), package.Voices.Select(voice => voice.Speaker));
        Assert.Equal(addedAt, Assert.Single(package.Voices[0].Samples).AddedAtUtc);

        var legacyPath = Path.Combine(directory.Path, "legacy.aegilibrary");
        await transfer.ExportPackageAsync([style], [effect], legacyPath, includeFonts: false);
        using (var archive = ZipFile.OpenRead(legacyPath))
        {
            using var manifestStream = archive.GetEntry("manifest.json")!.Open();
            using var manifest = JsonDocument.Parse(manifestStream);
            Assert.Equal(2, manifest.RootElement.GetProperty("version").GetInt32());
            Assert.False(manifest.RootElement.TryGetProperty("voices", out _));
        }

        var output = Path.Combine(directory.Path, "standalone");
        var destinations = transfer.GetIndependentDestinations([], [], output, voices: frozen.Voices);
        Assert.Equal(2, destinations.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        await transfer.ExportIndependentAsync([], [], output, voices: frozen.Voices);
        Assert.All(destinations, file => Assert.EndsWith(".aegivoice", file, StringComparison.Ordinal));
        using var received = new EffectLibraryRepository(Path.Combine(directory.Path, "received"));
        var import = Transfer(received);
        var preview = await import.AnalyzeImportAsync([path, .. destinations, legacyPath]);
        Assert.Equal(2, preview.Rows.Count(row => row.Kind == EffectLibraryItemKind.VOICE && row.Status == EffectLibraryImportStatus.NEW));
        Assert.Equal(2, preview.Rows.Count(row => row.Kind == EffectLibraryItemKind.VOICE && row.Status == EffectLibraryImportStatus.IDENTICAL));
        await import.CommitImportAsync(preview, new Dictionary<int, EffectLibraryImportDecision>());
        Assert.Equal(2, received.Snapshot.Voices.Length);
    }

    [Fact]
    public async Task AddingExportPresetsToV3PreservesVoicesAndEmbeddedFontsAfterReload()
    {
        using var directory = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        var voice = Voice("Singer", 17);
        var style = new SubtitleStylePreset(Guid.NewGuid(), "Style", new SubtitleStyle());
        var family = TestStylePackageStore.Family(style.Style.FontFamily);
        await repository.UpdateAsync(Guid.Empty, snapshot => snapshot with
        {
            Styles = new() { Presets = [style] }, FontFamilies = [family], Voices = [voice]
        });
        using var reopened = new EffectLibraryRepository(repository.DirectoryPath);
        using var library = new VideoExportPresetLibrary(reopened);
        var preset = new VideoExportPreset(Guid.NewGuid(), "Video", new());
        await library.UpsertAsync(preset);
        await repository.LoadAsync();
        Assert.Equal(preset, Assert.Single(repository.Snapshot.ExportPresets.Presets));
        Assert.Equal(style.Id, Assert.Single(repository.Snapshot.Styles.Presets).Id);
        Assert.Equal(family.Files[0].Sha256, Assert.Single(repository.Snapshot.FontFamilies).Files[0].Sha256);
        var role = Assert.Single(repository.Snapshot.Voices);
        Assert.Equal(voice.Speaker, role.Speaker);
        Assert.Equal(voice.Samples.Single().Sha256, Assert.Single(role.Samples).Sha256);
    }

    [Fact]
    public async Task VoiceReplacementMatchesOnlyItsIdAndPendingImportsAreRevisionBound()
    {
        using var directory = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        var transfer = Transfer(repository);
        var target = Voice("Existing", 5);
        var update = Voice("Renamed", 6);
        update = update with { Speaker = update.Speaker with { Id = target.Speaker.Id } };
        var sameName = Voice(target.Speaker.Name, 7);
        await repository.UpdateAsync(Guid.Empty, snapshot => snapshot with { Voices = [target] });
        var incoming = Path.Combine(directory.Path, "mixed.aegilibrary");
        await transfer.ExportPackageAsync([], [], incoming, voices: [update, sameName]);
        var preview = await transfer.AnalyzeImportAsync([incoming]);
        var conflict = Assert.Single(preview.Rows, row => row.CanReplace);
        Assert.Equal(target.Speaker.Id, conflict.TargetId);
        var addition = Assert.Single(preview.Rows, row => row.CanImport);
        Assert.Equal(target.Speaker.Name, addition.Name);

        await transfer.CommitImportAsync(preview, new Dictionary<int, EffectLibraryImportDecision>());

        Assert.Contains(repository.Snapshot.Voices, role => role.Speaker == target.Speaker);
        Assert.Contains(repository.Snapshot.Voices, role => role.Speaker == sameName.Speaker);
        var replace = new Dictionary<int, EffectLibraryImportDecision> { [conflict.Index] = EffectLibraryImportDecision.REPLACE };
        await Assert.ThrowsAsync<InvalidOperationException>(() => transfer.CommitImportAsync(preview, replace));
        var fresh = await transfer.AnalyzeImportAsync([incoming]);
        await transfer.CommitImportAsync(fresh, replace);
        Assert.Equal(update.Speaker, Assert.Single(repository.Snapshot.Voices, voice => voice.Speaker.Id == target.Speaker.Id).Speaker);
    }

    [Fact]
    public async Task FailedMixedImportLeavesNeitherVoiceNorStyleAndRejectsWavTampering()
    {
        using var directory = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(directory.Path, "library"));
        var transfer = Transfer(repository);
        var existing = new SubtitleStylePreset(Guid.NewGuid(), "Existing", new SubtitleStyle());
        var incoming = existing with { Id = Guid.NewGuid(), Name = "Incoming" };
        await repository.UpdateStylesAsync(snapshot => snapshot with { Presets = [existing] });
        var revision = repository.Snapshot.Revision;
        var path = Path.Combine(directory.Path, "voice.aegilibrary");
        await transfer.ExportPackageAsync([incoming], [], path, includeFonts: false, voices: [Voice("Incoming", 8)]);
        var preview = await transfer.AnalyzeImportAsync([path]);
        using var cancellation = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => transfer.CommitImportAsync(preview,
            new Dictionary<int, EffectLibraryImportDecision>(), () =>
            {
                cancellation.Cancel();
                cancellation.Token.ThrowIfCancellationRequested();
            }, cancellation.Token));

        Assert.Equal(revision, repository.Snapshot.Revision);
        Assert.Equal(existing, Assert.Single(repository.Snapshot.Styles.Presets));
        Assert.Empty(repository.Snapshot.Voices);
        Assert.Empty(Directory.GetFiles(repository.DirectoryPath, "*.wav", SearchOption.AllDirectories));
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var entry = Assert.Single(archive.Entries, entry => entry.FullName.EndsWith(".wav", StringComparison.Ordinal));
            await using var data = entry.Open();
            data.Position = 46;
            data.WriteByte(0xA0);
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => transfer.AnalyzeImportAsync([path]));
        Assert.Equal(revision, repository.Snapshot.Revision);
    }

    [Theory]
    [InlineData(4, 0)]
    [InlineData(22, 2)]
    [InlineData(34, 8)]
    [InlineData(40, 3)]
    public void VoiceClipRejectsInvalidRiffLengthPcmParametersAndDataLength(int offset, byte value)
    {
        var invalid = Wav(8);
        invalid[offset] = value;

        Assert.Throws<InvalidDataException>(() => new SpeakerVoiceClip(ImmutableArray.CreateRange(invalid), addedAt));
    }

    private static EffectLibraryTransferService Transfer(EffectLibraryRepository repository) =>
        new(repository, new TestFontFamilySource(), new TestFontFamilyValidator());

    private static SpeakerVoiceProfile Voice(string name, short pulse) =>
        new(new() { Name = name }, [new(ImmutableArray.CreateRange(Wav(pulse)), addedAt)]);

    private static byte[] Wav(short pulse)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true);
        const int PCM_BYTES = 16_000 * 3 * sizeof(short);
        writer.Write("RIFF"u8);
        writer.Write(36 + PCM_BYTES);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(16_000);
        writer.Write(32_000);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(PCM_BYTES);
        writer.Write(pulse);
        writer.Write(new byte[PCM_BYTES - sizeof(short)]);
        return buffer.ToArray();
    }
}
