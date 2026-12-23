using AegiNext.Application.Speakers;
using AegiNext.Core.Timing;
using AegiNext.Inference;

namespace AegiNext.Speech.Tests;

public sealed class SpeechTests
{
    [Fact]
    public async Task LocalWhisperImportRequiresProbeAndProtectsAnActiveLease()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(directory.FullName, "local.bin");
            var bytes = new byte[64];
            "lmgg"u8.CopyTo(bytes);
            await File.WriteAllBytesAsync(file, bytes);
            var store = new WhisperModelStore(directory.FullName);
            await Assert.ThrowsAsync<InvalidDataException>(() => store.ImportAsync(file, null, default));
            Assert.Empty(store.ReadLocalModels());
            store = new(directory.FullName, probeModel: (_, _) => Task.FromResult(true));
            var model = await store.ImportAsync(file, null, default);
            await store.ActivateAsync(model, default);
            var reopened = new WhisperModelStore(directory.FullName);
            Assert.Equal(model, reopened.ReadActiveModel());
            Assert.True(model.EnglishOnly);
            using (await store.AcquireAsync(model, default))
            {
                await Assert.ThrowsAsync<IOException>(() => reopened.UninstallAsync(model, default));
            }
            await reopened.UninstallAsync(model, default);
            Assert.Null(store.ReadActiveModel());
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task ManualDeviceIsNeverReplacedOnInferenceFailure()
    {
        var request = new SpeakerInferenceRequest(new("", "", null, null), [], Backend: InferenceBackend.Gpu);
        BackendCapability[] devices = [new(InferenceBackend.Gpu, true), new(InferenceBackend.Cpu, true)];
        var attempts = new List<InferenceBackend?>();
        Task<SpeakerInferenceOutput> Run(SpeakerInferenceRequest selected)
        {
            attempts.Add(selected.Backend);
            if (selected.Backend == InferenceBackend.Gpu)
            {
                throw new InferenceBackendException("device lost");
            }
            return Task.FromResult(new SpeakerInferenceOutput([], []));
        }

        await Assert.ThrowsAsync<InferenceBackendException>(() =>
            SpeakerInferencePipeline.RunWithFallbackAsync(request, devices, Run, default));
        Assert.Equal([InferenceBackend.Gpu], attempts);
        attempts.Clear();
        var result = await SpeakerInferencePipeline.RunWithFallbackAsync(request with { Backend = null }, devices, Run, default);
        Assert.Equal([InferenceBackend.Gpu, InferenceBackend.Cpu], attempts);
        Assert.Contains("device lost", result.ComputeFallbackReason);
    }

    [Fact]
    public void PendingAndShortTurnsAreProtectedDuringGroupReview()
    {
        var role = Guid.NewGuid();
        var pending = new SpeakerTurnPreview(Guid.NewGuid(), Guid.Empty, new(0), new(1), "text", false,
            "speaker_identity_uncertain", false, 0);
        Assert.True(pending.CanAssignGroup(role));
        Assert.False(pending.CanApply);
        var reviewed = pending.Assign(role, true);
        Assert.True(reviewed.CanApply);
        Assert.False(reviewed.CanAssignGroup(role));
        var shortTurn = pending with { End = new MediaTime(1, 10) };
        Assert.False(shortTurn.CanAssignGroup(role));
        Assert.False(shortTurn.Assign(role, true).CanApply);
        Assert.False((pending with { RecognizedSpeakerId = Guid.NewGuid() }).CanAssignGroup(role));
    }

    [Fact]
    public void TranscriptionUsesHalfOpenTokenCentersAndRejectsUnsupportedLanguages()
    {
        var model = WhisperModelCatalog.Find("tiny.en")!;
        var request = new TranscriptionRequest(model, "en", 10, 20);
        var segment = new SpeechSegment(0, 30, "one two three")
        {
            Tokens = [new("one", 0, 10, 1), new(" two", 10, 20, 1), new(" three", 15, 25, 1)]
        };
        Assert.Equal("two", request.MatchText([segment]));
        Assert.Throws<ArgumentException>(() => (request with { Language = "zh" }).Validate());
    }

    [Fact]
    public void TrainingUsesTheNextVersionAndRejectsDuplicateClips()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "sample.wav");
            SpeakerWaveFile.Write(path, Enumerable.Repeat(0.2f, 4 * SpeakerWaveFile.SAMPLE_RATE).ToArray());
            var clip = new SpeakerVoiceClip([.. File.ReadAllBytes(path)], DateTimeOffset.UtcNow);
            var role = new SpeakerVoiceProfile(SpeakerVoiceTraining.CreateRole("Alice"), [clip]) { LastModelVersion = 3 };
            var package = SpeakerModelCatalog.Packages.First(item => item.Kind == SpeakerModelKind.EMBEDDING);
            var vector = new float[SpeakerModelCatalog.EmbeddingDimension(package.Id)];
            vector[0] = 1;
            var inputs = new Dictionary<string, float[]> { [clip.Sha256] = vector };
            var model = SpeakerVoiceTraining.Create(role, [clip], package, inputs);
            Assert.Equal(4, model.Version);
            Assert.True(SpeakerModelCatalog.IsCompatible(model, package));
            Assert.True(model.MatchesLibrary(role.Samples));
            Assert.Throws<InvalidDataException>(() => SpeakerVoiceTraining.Create(role, [clip, clip], package, inputs));
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
