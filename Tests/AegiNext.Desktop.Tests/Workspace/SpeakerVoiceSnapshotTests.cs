using AegiNext.Application.Presets;
using AegiNext.Application.Tasks;
using AegiNext.Desktop.Tests.EffectLibrary;
using AegiNext.Application.Speakers;
using AegiNext.Desktop.EffectLibrary.Transfer;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Desktop.Speech;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class SpeakerVoiceSnapshotTests
{
    private static readonly SpeakerModelPackage package = SpeakerModelCatalog.Packages.Single(item => item.Id == "campplus-zh-en");

    [Fact]
    public async Task DuplicateSubmissionAndCancellationBeforeTheExtractorLeaseCannotPublishAResult()
    {
        using var root = new TemporaryWorkbenchDirectory();
        await using var application = EffectLibraryTestFonts.CreateOwner(root.Path);
        await application.Initialization;
        var speaker = CreateRole(root.Path).Speaker;
        await application.EffectLibrary.RegisterVoiceSampleAsync(speaker, Path.Combine(root.Path, "first.wav"));
        var profile = Assert.Single(application.EffectLibrary.Snapshot.Voices);
        var training = application.VoiceTraining;
        var store = new SpeakerModelStore(root.Path);
        Directory.CreateDirectory(store.DirectoryPath);
        using var busy = File.Open(Path.Combine(store.DirectoryPath, ".catalog.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var extractor = store.Catalog.Single(item => item.Kind == SpeakerModelKind.EMBEDDING);
        training.Start(profile, profile.Samples, extractor);
        Assert.Throws<InvalidOperationException>(() => training.Start(profile, profile.Samples, extractor));
        training.Cancel(speaker.Id);
        await application.Tasks.DrainAsync();
        Assert.Equal(AegiTaskState.Cancelled, training.Status(speaker.Id)?.State);
        Assert.Empty(Assert.Single(application.EffectLibrary.Snapshot.Voices).Models);
    }

    [Fact]
    public async Task CachedAndAppliedIdentitiesStaySeparateEvenWhenTheyShareRecordings()
    {
        using var root = new TemporaryWorkbenchDirectory();
        await using var cache = new SpeakerEmbeddingCache(root.Path);
        var role = CreateRole(root.Path);
        var file = role.Samples[0];
        var fallback = new SpeakerVoiceProfile(SpeakerVoiceLibraryService.CreateRole("Second"), [file]);
        var clone = new SpeakerVoiceProfile(SpeakerVoiceLibraryService.CreateRole("Third"), [file]);
        var cold = await SpeakerVoiceSnapshot.PrepareAsync([role, fallback, clone], package, false, cache, root.Path, default);
        Assert.Single(cold.Templates);
        Assert.Equal(2, cold.References.Count);
        Assert.Single(cold.References.Select(item => item.AudioPath).Distinct());
        var count = 0;
        var computed = new Dictionary<string, float[]>();
        var loaded = SpeakerInferenceWorker.Enroll(new(new("", "", null, null), cold.References, Templates: cold.Templates),
            _ =>
            {
                count++;
                return UnitVector(1);
            }, computed, (_, _, _) => { });
        Assert.Equal(1, count);
        Assert.Equal(2, loaded.Count);
        await cache.WriteAsync(cold.Batch, computed, default);
        var hot = await SpeakerVoiceSnapshot.PrepareAsync([role with { Samples = [] }, fallback], package, false, cache, root.Path, default);
        Assert.Single(hot.Batch.Hits);
        Assert.Empty(Assert.Single(hot.References).AudioPath);
        var cached = SpeakerInferenceWorker.Enroll(new(new("", "", null, null), hot.References, Templates: hot.Templates,
            Cached: hot.Batch.Hits), _ => throw new InvalidOperationException(), [], (_, _, _) => { });
        var index = new SpeakerVoiceIndex(cached, SpeakerRecognitionPolicy.CamPlus, hot.Templates);
        var match = index.Rank(UnitVector(0), out var evidence);
        Assert.Equal(role.Speaker.Id, match[0].RoleId);
        Assert.False(evidence[0].HasOriginalAudio);
        Assert.Null(index.Reference(role.Speaker.Id));
        Assert.Equal(fallback.Speaker.Id, index.Rank(UnitVector(1))[0].RoleId);
    }

    [Fact]
    public async Task IncompatibleVersionsDoNotSilentlyFallBackAndAudioIsOnlyUsedForEnrollment()
    {
        using var root = new TemporaryWorkbenchDirectory();
        var role = CreateRole(root.Path);
        await using var cache = new SpeakerEmbeddingCache(root.Path);
        var other = new SpeakerModelPackage(package.Kind, package.Id, package.Name,
            package.Files[0] with { Sha256 = new string('a', 64) });
        var skipped = await SpeakerVoiceSnapshot.PrepareAsync([role], other, true, cache, root.Path, default);
        Assert.Empty(skipped.References);
        Assert.Empty(skipped.Templates);
        Assert.Equal(role.ActiveModelId, Assert.Single(skipped.IncompatibleModels).ModelVersionId);
        var applied = await SpeakerVoiceSnapshot.PrepareAsync([role], package, true, cache, root.Path, default);
        var computed = new Dictionary<string, float[]>();
        var audio = SpeakerInferenceWorker.Enroll(new(new("", "", "vox", "chunk"), applied.References, Templates: applied.Templates),
            _ => UnitVector(1), computed, (_, _, _) => { });
        Assert.Single(computed);
        var index = new SpeakerVoiceIndex(audio, SpeakerRecognitionPolicy.CamPlus, applied.Templates);
        Assert.Equal(role.Samples[0].Sha256, index.Reference(role.Speaker.Id)?.Reference.Sha256);
        Assert.Equal(0d, index.Rank(UnitVector(1)).Single().Score);
        Assert.Equal(1, index.Rank(UnitVector(0)).Single().SampleCount);
    }

    [Fact]
    public async Task RecursiveExportPreservesHiddenSelectionAndOmitsActiveState()
    {
        using var root = new TemporaryWorkbenchDirectory();
        var role = CreateRole(root.Path);
        var empty = new SpeakerVoiceProfile(SpeakerVoiceLibraryService.CreateRole("Empty"), []);
        EffectLibraryExportRequest? captured = null;
        using var dialog = new EffectLibraryExportDialogViewModel(new EffectLibrarySnapshot { Voices = [role, empty] },
            (request, _) =>
            {
                captured = request;
                return Task.FromResult(true);
            }, selection: new(role.Speaker.Id, null, role.ActiveModelId));
        var voices = dialog.Roots[2];
        var node = voices.Children[0];
        Assert.Null(voices.IsChecked);
        Assert.Null(node.IsChecked);
        Assert.True(node.Children[1].IsChecked);
        Assert.Equal(1, dialog.SelectedCount);
        dialog.SearchText = "first.wav";
        Assert.Single(node.Children);
        Assert.Equal(1, dialog.HiddenSelectedCount);
        node.IsChecked = true;
        Assert.True(voices.IsChecked);
        dialog.SearchText = string.Empty;
        Assert.Null(node.IsChecked);
        voices.Children[1].IsChecked = true;
        await dialog.ExportSelectedCommand.ExecuteAsync(null);
        Assert.NotNull(captured);
        Assert.Equal(2, captured.Voices.Length);
        var selected = captured.Voices[0];
        Assert.True(selected.IsPartial);
        Assert.Null(selected.ActiveModelId);
        Assert.Equal(role.ActiveModelId, Assert.Single(selected.Models).Id);
        Assert.Equal(role.Samples[0], Assert.Single(selected.Samples));
        Assert.Equal(empty.Speaker, captured.Voices[1].Speaker);
    }

    private static SpeakerVoiceProfile CreateRole(string directory)
    {
        var role = SpeakerVoiceLibraryService.CreateRole("Role");
        var clips = new[] { "first.wav", "second.wav" }.Select((name, index) =>
        {
            var path = Path.Combine(directory, name);
            SpeakerWaveFile.Write(path, Enumerable.Repeat(0.1f + index * 0.1f, 4 * SpeakerWaveFile.SAMPLE_RATE).ToArray());
            return new SpeakerVoiceClip([.. File.ReadAllBytes(path)], DateTimeOffset.UtcNow, new(SpeakerVoiceOriginKind.FILE, name));
        }).ToArray();
        var model = SpeakerVoiceModel.Create(role.Id, 1, new(package.Id, package.Files[0].Sha256, 192), [clips[0]], [UnitVector(0)]);
        return new(role, [.. clips]) { Models = [model], ActiveModelId = model.Id, LastModelVersion = 1 };
    }

    private static float[] UnitVector(int index)
    {
        var vector = new float[192];
        vector[index] = 1;
        return vector;
    }
}
