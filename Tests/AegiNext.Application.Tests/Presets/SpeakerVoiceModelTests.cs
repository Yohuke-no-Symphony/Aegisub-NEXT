using System.Collections.Immutable;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using AegiNext.Application.Presets;
using AegiNext.Application.Speakers;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Application.Tests.Presets;

public sealed class SpeakerVoiceModelTests
{
    private static readonly SpeakerVoiceModelCompatibility compatibility = new("test", new string('b', 64), 2);

    [Fact]
    public void ModelUsesNormalizedSumAndIndependentPerSampleEvidence()
    {
        var role = Voice();
        var model = Train(role);
        Assert.Equal(new[] { 1f, 0f }, model.Content.Centroid.ToArray());
        Assert.Equal(-0.28, model.Content.PeerScores[0]!.Value, 5);
        Assert.Equal(model.Content.PeerScores[0], model.Content.PeerScores[1]);
        Assert.Equal(new MediaTime(8), model.Duration);
        Assert.True(model.MatchesLibrary(role.Samples.Reverse()));
        Assert.False(model.MatchesLibrary(role.Samples.Take(1)));
        Assert.Throws<InvalidDataException>(() => SpeakerVoiceModel.Create(role.Speaker.Id, 1, compatibility,
            role.Samples, [[1, 0], [float.NaN, 0]]));
        Assert.Throws<InvalidDataException>(() => SpeakerVoiceModel.Create(role.Speaker.Id, 1, compatibility,
            role.Samples, [[1, 0], [-1, 0]]));
    }

    [Fact]
    public async Task ModelsSurviveSampleDeletionAndUseMonotonicVersionNumbers()
    {
        using var root = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(root.Path, "store"));
        var voice = Voice();
        await PutAsync(repository, voice);
        var first = Train(voice);
        await repository.AddVoiceModelAsync(first);
        Assert.Null(repository.Snapshot.Voices[0].ActiveModel);
        await repository.ApplyVoiceModelAsync(voice.Speaker.Id, first.Id);
        var second = Train(voice, 2);
        await repository.AddVoiceModelAsync(second);
        var storage = Path.Combine(repository.DirectoryPath, "voice-models");
        Assert.Single(Directory.GetFiles(storage, "*.aevm"));
        await repository.RemoveVoiceSampleAsync(voice.Speaker.Id, voice.Samples[0].Sha256);
        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.AddVoiceModelAsync(Train(voice, 3)));
        using var reopened = new EffectLibraryRepository(repository.DirectoryPath);
        await reopened.LoadAsync();
        var loaded = Assert.Single(reopened.Snapshot.Voices);
        Assert.Equal(first.Id, loaded.ActiveModel!.Id);
        Assert.Equal(first.Sha256, loaded.ActiveModel.Sha256);
        Assert.False(loaded.ActiveModel.MatchesLibrary(loaded.Samples));
        await reopened.RemoveVoiceModelAsync(voice.Speaker.Id, first.Id);
        Assert.Null(reopened.Snapshot.Voices[0].ActiveModelId);
        Assert.Single(Directory.GetFiles(storage, "*.aevm"));
        await reopened.RemoveVoiceModelAsync(voice.Speaker.Id, second.Id);
        Assert.Empty(Directory.GetFiles(storage, "*.aevm"));
        await repository.RefreshAsync();
        Assert.Equal(2, repository.Snapshot.Voices[0].LastModelVersion);
    }

    [Fact]
    public async Task LocalSchemaUpgradesOnlyWithFirstModelAndRejectsChangedContentWithoutPublishingIt()
    {
        using var root = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(root.Path, "store"));
        var voice = Voice();
        await PutAsync(repository, voice);
        using var legacy = JsonDocument.Parse(await File.ReadAllBytesAsync(repository.ManifestPath));
        Assert.Equal(5, legacy.RootElement.GetProperty("version").GetInt32());
        Assert.False(legacy.RootElement.GetProperty("voices")[0].TryGetProperty("models", out _));
        var first = Train(voice);
        await repository.AddVoiceModelAsync(first);
        var before = repository.Snapshot;
        using var extended = JsonDocument.Parse(await File.ReadAllBytesAsync(repository.ManifestPath));
        Assert.Equal(6, extended.RootElement.GetProperty("version").GetInt32());
        var path = Path.Combine(repository.DirectoryPath, "voice-models", first.Sha256 + ".aevm");
        var bytes = await File.ReadAllBytesAsync(path);
        Assert.Equal(first.SizeBytes, bytes.LongLength);
        Assert.DoesNotContain("private.wav", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
        bytes[^1] ^= 1;
        await File.WriteAllBytesAsync(path, bytes);
        await Assert.ThrowsAsync<InvalidDataException>(() => repository.LoadAsync());
        Assert.Same(before, repository.Snapshot);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
    }

    [Theory]
    [InlineData(true, 3, 2)]
    [InlineData(false, 6, 5)]
    public async Task PartialSamplesUseScopedFormatAndCompleteSamplesKeepLegacyFormat(bool standalone, int scoped, int complete)
    {
        using var root = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(root.Path, "store"));
        var transfer = Transfer(repository);
        var role = Voice();
        var path = Path.Combine(root.Path, standalone ? "a.aegivoice" : "a.aegilibrary");
        foreach (var partial in new[] { false, true })
        {
            var selected = partial ? role with { IsPartial = true, Samples = [role.Samples[0]] } : role;
            if (standalone)
            {
                await transfer.ExportVoiceAsync(selected, path);
            }
            else
            {
                await transfer.ExportPackageAsync([], [], path, includeFonts: false, voices: [selected]);
            }
            using var zip = ZipFile.OpenRead(path);
            using var document = JsonDocument.Parse(zip.GetEntry("manifest.json")!.Open());
            Assert.Equal(partial ? scoped : complete, document.RootElement.GetProperty("version").GetInt32());
            var profile = document.RootElement.GetProperty("voices")[0];
            Assert.Equal(partial, profile.TryGetProperty("scope", out var scope));
            Assert.Equal(partial, profile.TryGetProperty("models", out _));
            if (partial)
            {
                Assert.Equal("samples", scope.GetString());
            }
            Assert.Equal(selected.Samples.Length + 1, zip.Entries.Count);
        }
    }

    [Theory]
    [InlineData(true, false, 3, "models")]
    [InlineData(false, false, 6, "models")]
    [InlineData(true, true, 3, "samples+models")]
    [InlineData(false, true, 6, "samples+models")]
    public async Task ExportOmitsLocalActivationAndUnselectedRecordings(bool standalone, bool samples, int version, string scope)
    {
        using var root = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(root.Path, "store"));
        var transfer = Transfer(repository);
        var voice = Voice();
        var first = Train(voice);
        var second = Train(voice, 2);
        var selected = voice with
        {
            Models = [first, second],
            ActiveModelId = first.Id,
            LastModelVersion = 2,
            Samples = samples ? [voice.Samples[1]] : []
        };
        var path = Path.Combine(root.Path, standalone ? "role.aegivoice" : "library.aegilibrary");
        if (standalone)
        {
            await transfer.ExportVoiceAsync(selected, path);
        }
        else
        {
            await EffectLibraryPackageStore.SaveAsync(new() { Voices = [selected], IncludesFonts = false }, path);
        }
        using (var zip = ZipFile.OpenRead(path))
        {
            Assert.Equal(samples ? 3 : 2, zip.Entries.Count);
            Assert.NotNull(zip.GetEntry("voice-models/" + first.Sha256 + ".aevm"));
            using var manifest = JsonDocument.Parse(zip.GetEntry("manifest.json")!.Open());
            Assert.Equal(version, manifest.RootElement.GetProperty("version").GetInt32());
            var profile = manifest.RootElement.GetProperty("voices")[0];
            Assert.Equal(scope, profile.GetProperty("scope").GetString());
            Assert.False(profile.TryGetProperty("activeModelId", out _));
            Assert.False(profile.TryGetProperty("lastModelVersion", out _));
            Assert.DoesNotContain("isImported", profile.GetRawText(), StringComparison.Ordinal);
            if (!samples)
            {
                Assert.DoesNotContain("private.wav", profile.GetRawText(), StringComparison.Ordinal);
            }
        }
        var preview = await transfer.AnalyzeImportAsync([path]);
        Assert.Equal(2, Assert.Single(preview.Rows).VoiceModelCount);
        await transfer.CommitImportAsync(preview, new Dictionary<int, EffectLibraryImportDecision>());
        var imported = Assert.Single(repository.Snapshot.Voices);
        Assert.Null(imported.ActiveModelId);
        Assert.Equal(samples ? 1 : 0, imported.Samples.Length);
        Assert.Equal(2, imported.Models.Length);
        Assert.All(imported.Models, model => Assert.True(model.IsImported));
        Assert.False(imported.IsPartial);
        Assert.Equal(EffectLibraryImportStatus.IDENTICAL, Assert.Single((await transfer.AnalyzeImportAsync([path])).Rows).Status);
    }

    [Fact]
    public async Task ComplementaryPackagesMergeAtomicallyAndPreserveLocalActivationAndProfile()
    {
        using var root = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(root.Path, "store"));
        var transfer = Transfer(repository);
        var role = Voice();
        var local = role with { Speaker = role.Speaker with { Name = "Local", Color = "#123456" } };
        await PutAsync(repository, local);
        var active = Train(local);
        await repository.AddVoiceModelAsync(active);
        await repository.ApplyVoiceModelAsync(local.Speaker.Id, active.Id);
        var model = SpeakerVoiceModel.Create(role.Speaker.Id, 1, compatibility, [role.Samples[0]], [[0, 1]]);
        var samplePath = Path.Combine(root.Path, "sample.aegivoice");
        var modelPath = Path.Combine(root.Path, "model.aegivoice");
        await transfer.ExportVoiceAsync(role with { Samples = [Clip(15), role.Samples[0]], IsPartial = true }, samplePath);
        await transfer.ExportVoiceAsync(role with { Samples = [], Models = [model] }, modelPath);
        var preview = await transfer.AnalyzeImportAsync([samplePath, modelPath]);
        Assert.All(preview.Rows, row =>
        {
            Assert.True(row.CanMergeProfile);
            Assert.True(row.IsVoiceMerge);
            Assert.Null(row.ConflictGroupId);
            Assert.False(row.CanReplace);
        });
        var before = repository.Snapshot;
        await Assert.ThrowsAsync<IOException>(() => transfer.CommitImportAsync(preview,
            new Dictionary<int, EffectLibraryImportDecision>(), () => throw new IOException("Rollback")));
        Assert.Same(before, repository.Snapshot);
        Assert.Single(Directory.GetFiles(Path.Combine(repository.DirectoryPath, "voice-models")));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(repository.DirectoryPath, "voices")).Length);
        await transfer.CommitImportAsync(preview, new Dictionary<int, EffectLibraryImportDecision>());
        var result = Assert.Single(repository.Snapshot.Voices);
        Assert.Equal(3, result.Samples.Length);
        Assert.Equal(active.Id, result.ActiveModelId);
        Assert.Equal(local.Speaker, result.Speaker);
        Assert.Equal(2, result.Models[1].Version);
        Assert.Equal(model.Id, result.Models[1].Id);
        var metadata = await transfer.AnalyzeImportAsync([samplePath]);
        Assert.True(Assert.Single(metadata.Rows).CanMergeProfile);
        await transfer.CommitImportAsync(metadata, new Dictionary<int, EffectLibraryImportDecision>
        {
            [0] = EffectLibraryImportDecision.MERGE_PROFILE
        });
        Assert.Equal(role.Speaker, repository.Snapshot.Voices[0].Speaker);
    }

    [Fact]
    public async Task ConflictingUuidRequiresExplicitNewVersionAndLeavesOtherContentImportable()
    {
        using var root = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(root.Path, "store"));
        var transfer = Transfer(repository);
        var role = Voice();
        await PutAsync(repository, role);
        var original = Train(role);
        await repository.AddVoiceModelAsync(original);
        var collision = SpeakerVoiceModel.Create(role.Speaker.Id, 1, compatibility, [role.Samples[0]], [[0, 1]]) with
        {
            Id = original.Id
        };
        var path = Path.Combine(root.Path, "collision.aegivoice");
        await transfer.ExportVoiceAsync(role with { Samples = [Clip(9)], Models = [collision] }, path);
        var preview = await transfer.AnalyzeImportAsync([path]);
        var conflict = Assert.Single(preview.Rows, row => row.CanImportAsNewVersion);
        Assert.Equal(EffectLibraryImportConflictReason.VOICE_MODEL_ID, conflict.ConflictReason);
        Assert.False(conflict.CanImport);
        await transfer.CommitImportAsync(preview, new Dictionary<int, EffectLibraryImportDecision>());
        Assert.Equal(3, repository.Snapshot.Voices[0].Samples.Length);
        Assert.Single(repository.Snapshot.Voices[0].Models);
        var retry = await transfer.AnalyzeImportAsync([path]);
        await transfer.CommitImportAsync(retry, new Dictionary<int, EffectLibraryImportDecision>
        {
            [retry.Rows.Single(row => row.CanImportAsNewVersion).Index] = EffectLibraryImportDecision.AS_NEW_VERSION
        });
        var versions = repository.Snapshot.Voices[0].Models;
        Assert.Equal(original.Id, versions[0].Id);
        Assert.NotEqual(original.Id, versions[1].Id);
        Assert.Equal(collision.Sha256, versions[1].Sha256);
        Assert.Equal(2, versions[1].Version);
    }

    [Fact]
    public async Task LegacyReplacementOnlyReplacesSamplesAndProfile()
    {
        using var root = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(root.Path, "store"));
        var transfer = Transfer(repository);
        var role = Voice();
        await PutAsync(repository, role);
        var original = Train(role);
        await repository.AddVoiceModelAsync(original);
        await repository.ApplyVoiceModelAsync(role.Speaker.Id, original.Id);
        var path = Path.Combine(root.Path, "legacy.aegivoice");
        await transfer.ExportVoiceAsync(role with { Samples = [Clip(9)] }, path);
        var preview = await transfer.AnalyzeImportAsync([path]);
        Assert.True(Assert.Single(preview.Rows).CanReplace);
        await transfer.CommitImportAsync(preview, new Dictionary<int, EffectLibraryImportDecision>
        {
            [0] = EffectLibraryImportDecision.REPLACE
        });
        var result = Assert.Single(repository.Snapshot.Voices);
        Assert.Single(result.Samples);
        Assert.Equal(original.Id, result.ActiveModelId);
        Assert.Equal(original.Id, Assert.Single(result.Models).Id);
        Assert.Equal(1, result.LastModelVersion);
    }

    [Fact]
    public async Task TrainingCommitRechecksOnlySelectedSamplesAndAssignsNumbersInsideTheTransaction()
    {
        using var root = new TemporaryProjectDirectory();
        using var first = new EffectLibraryRepository(Path.Combine(root.Path, "store"));
        using var second = new EffectLibraryRepository(first.DirectoryPath);
        var role = Voice();
        await PutAsync(first, role);
        var frozen = SpeakerVoiceModel.Create(role.Speaker.Id, 1, compatibility, [role.Samples[0]], [[0, 1]],
            SpeakerVoiceModel.Fingerprint(role.Samples));
        var concurrent = SpeakerVoiceModel.Create(role.Speaker.Id, 1, compatibility, [role.Samples[0]], [[0, 1]],
            SpeakerVoiceModel.Fingerprint(role.Samples));
        await second.RenameVoiceAsync(role.Speaker.Id, "Renamed");
        await second.RemoveVoiceSampleAsync(role.Speaker.Id, role.Samples[1].Sha256);
        await second.AddVoiceModelAsync(concurrent);
        await second.RemoveVoiceModelAsync(role.Speaker.Id, concurrent.Id);
        await first.AddVoiceModelAsync(frozen);
        var committed = Assert.Single(first.Snapshot.Voices);
        Assert.Equal("Renamed", committed.Speaker.Name);
        var model = Assert.Single(committed.Models);
        Assert.Equal(frozen.Id, model.Id);
        Assert.Equal(2, model.Version);
        Assert.False(model.MatchesLibrary(committed.Samples));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.AddVoiceModelAsync(concurrent, cancelled.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => SpeakerVoiceModel.Create(role.Speaker.Id, 1, compatibility,
            [role.Samples[0]], [[0, 1]], cancellationToken: cancelled.Token));
        await second.RemoveVoiceAsync(role.Speaker.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => first.AddVoiceModelAsync(concurrent));
        Assert.Empty(Directory.GetFiles(Path.Combine(second.DirectoryPath, "voice-models")));
    }

    [Fact]
    public async Task ConflictsBetweenTwoSourcesDoNotBlockComplementarySamplesOrDifferentSpeakersWithTheSameName()
    {
        using var root = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(root.Path, "store"));
        var transfer = Transfer(repository);
        var role = Voice();
        var original = Train(role);
        var duplicate = SpeakerVoiceModel.Create(role.Speaker.Id, 1, compatibility, [role.Samples[0]], [[0, 1]]) with
        {
            Id = original.Id
        };
        var firstPath = Path.Combine(root.Path, "a.aegivoice");
        var secondPath = Path.Combine(root.Path, "b.aegivoice");
        var thirdPath = Path.Combine(root.Path, "c.aegivoice");
        await transfer.ExportVoiceAsync(role with { Samples = [], Models = [original] }, firstPath);
        await transfer.ExportVoiceAsync(role with { Samples = [role.Samples[0]], Models = [duplicate] }, secondPath);
        await transfer.ExportVoiceAsync(Voice() with { Samples = [role.Samples[1]], IsPartial = true }, thirdPath);
        var preview = await transfer.AnalyzeImportAsync([firstPath, secondPath, thirdPath]);
        var conflict = Assert.Single(preview.Rows, row => row.CanImportAsNewVersion);
        Assert.Throws<InvalidDataException>(() =>
        {
            _ = transfer.CommitImportAsync(preview, new Dictionary<int, EffectLibraryImportDecision>
            {
                [conflict.Index] = EffectLibraryImportDecision.IMPORT
            });
        });
        await transfer.CommitImportAsync(preview, new Dictionary<int, EffectLibraryImportDecision>
        {
            [conflict.Index] = EffectLibraryImportDecision.AS_NEW_VERSION
        });
        Assert.Equal(2, repository.Snapshot.Voices.Length);
        var merged = Assert.Single(repository.Snapshot.Voices, voice => voice.Speaker.Id == role.Speaker.Id);
        Assert.Single(merged.Samples);
        Assert.Equal(2, merged.Models.Length);
        Assert.Equal(original.Id, merged.Models[0].Id);
        Assert.NotEqual(original.Id, merged.Models[1].Id);
        Assert.Equal(2, merged.Models[1].Version);
        Assert.Equal(duplicate.Sha256, merged.Models[1].Sha256);
    }

    [Fact]
    public async Task UnsupportedContractCanBeStoredAndReExportedButCannotBeApplied()
    {
        using var root = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(root.Path, "store"));
        var transfer = Transfer(repository);
        var role = Voice();
        var incompatible = SpeakerVoiceModel.Create(role.Speaker.Id, 1, compatibility with { AlgorithmVersion = 2 },
            [role.Samples[0]], [[0, 1]]);
        var path = Path.Combine(root.Path, "future.aegivoice");
        await transfer.ExportVoiceAsync(role with { Samples = [], Models = [incompatible] }, path);
        var preview = await transfer.AnalyzeImportAsync([path]);
        await transfer.CommitImportAsync(preview, new Dictionary<int, EffectLibraryImportDecision>());
        var imported = Assert.Single(repository.Snapshot.Voices);
        Assert.False(Assert.Single(imported.Models).Compatibility.IsSupported);
        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.ApplyVoiceModelAsync(role.Speaker.Id, incompatible.Id));
        await transfer.ExportVoiceAsync(imported, path);
        Assert.Equal(EffectLibraryImportStatus.IDENTICAL, Assert.Single((await transfer.AnalyzeImportAsync([path])).Rows).Status);
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("active")]
    [InlineData("scope")]
    [InlineData("downgrade")]
    [InlineData("hash")]
    [InlineData("missing")]
    [InlineData("extra")]
    [InlineData("centroid")]
    [InlineData("nonfinite")]
    public async Task MalformedPackageRejectedBeforeImportEvenWithRecomputedFileHash(string damage)
    {
        using var root = new TemporaryProjectDirectory();
        using var repository = new EffectLibraryRepository(Path.Combine(root.Path, "store"));
        var transfer = Transfer(repository);
        var local = Voice();
        await PutAsync(repository, local);
        var before = repository.Snapshot;
        var role = Voice();
        var original = Train(role);
        var good = Path.Combine(root.Path, "good.aegivoice");
        var path = Path.Combine(root.Path, "broken.aegivoice");
        await transfer.ExportVoiceAsync(role, good);
        await transfer.ExportVoiceAsync(role with { Samples = [], Models = [original] }, path);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var manifest = zip.GetEntry("manifest.json")!;
            JsonNode document;
            using (var stream = manifest.Open())
            {
                document = JsonNode.Parse(stream)!;
            }
            var profile = document["voices"]![0]!;
            var model = zip.GetEntry("voice-models/" + original.Sha256 + ".aevm")!;
            switch (damage)
            {
                case "owner":
                    profile["id"] = Guid.NewGuid().ToString();
                    break;
                case "active":
                    profile["activeModelId"] = original.Id.ToString();
                    break;
                case "scope":
                    profile["scope"] = "samples";
                    break;
                case "downgrade":
                    document["version"] = 1;
                    break;
                case "missing":
                    model.Delete();
                    break;
                case "extra":
                    zip.CreateEntry("voice-models/" + new string('a', 64) + ".aevm");
                    break;
                default:
                    var bytes = original.Bytes.ToArray();
                    var centroidOffset = bytes.Length - (original.SampleCount * (32 + 2 * sizeof(float))) - 2 * sizeof(float);
                    var offset = damage == "centroid" ? centroidOffset : bytes.Length - sizeof(float);
                    BitConverter.GetBytes(damage == "centroid" ? -1f : float.NaN).CopyTo(bytes, offset);
                    var hash = damage == "hash" ? original.Sha256 : Convert.ToHexStringLower(SHA256.HashData(bytes));
                    profile["models"]![0]!["sha256"] = hash;
                    model.Delete();
                    using (var modified = zip.CreateEntry("voice-models/" + hash + ".aevm").Open())
                    {
                        modified.Write(bytes);
                    }
                    break;
            }
            manifest.Delete();
            using var output = zip.CreateEntry("manifest.json").Open();
            output.Write(JsonSerializer.SerializeToUtf8Bytes(document));
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => transfer.AnalyzeImportAsync([good, path]));
        Assert.Same(before, repository.Snapshot);
        Assert.False(Directory.Exists(Path.Combine(repository.DirectoryPath, "voice-models")));
    }

    private static EffectLibraryTransferService Transfer(EffectLibraryRepository repository) =>
        new(repository, new TestFontFamilySource(), new TestFontFamilyValidator());

    private static async Task PutAsync(EffectLibraryRepository repository, SpeakerVoiceProfile role)
    {
        await repository.LoadAsync();
        await repository.UpdateAsync(repository.Snapshot.Revision, current => current with { Voices = [role] });
    }

    private static SpeakerVoiceModel Train(SpeakerVoiceProfile voice, int version = 1) =>
        SpeakerVoiceModel.Create(voice.Speaker.Id, version, compatibility, voice.Samples, [[0.6f, 0.8f], [0.6f, -0.8f]]);

    private static SpeakerVoiceProfile Voice() =>
        new(new ProjectSpeaker { Name = "Voice" }, [Clip(3), Clip(7)]);

    private static SpeakerVoiceClip Clip(short pulse)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true);
        const int PCM_BYTES = 16_000 * 4 * sizeof(short);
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
        return new(ImmutableArray.CreateRange(buffer.ToArray()), DateTimeOffset.UtcNow, new(SpeakerVoiceOriginKind.FILE, "private.wav"));
    }
}
