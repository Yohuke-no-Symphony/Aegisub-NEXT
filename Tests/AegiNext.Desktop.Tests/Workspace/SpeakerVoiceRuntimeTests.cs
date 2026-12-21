using System.Diagnostics;
using Xunit.Abstractions;
using AegiNext.Application.Speakers;
using AegiNext.Application.Presets;
using AegiNext.Desktop.Tests.EffectLibrary;
using AegiNext.Application.Tasks;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Desktop.Speech;
using AegiNext.Desktop.Startup;
using AegiNext.Inference;

namespace AegiNext.Desktop.Tests.Workspace;

[Collection("Workspace session")]
public sealed class SpeakerVoiceRuntimeTests(ITestOutputHelper output)
{
    [McpSpeakerRuntimeFact]
    public async Task OnnxFeatureBankPreservesTheNativeVoiceIdentity()
    {
        using var root = new TemporaryWorkbenchDirectory();
        var models = new SpeakerAnalysisModels(Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_SEGMENTATION")!,
            Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_EMBEDDING")!, null, null);
        var sample = new SpeakerVoiceReference(Guid.NewGuid(), "reference",
            Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_WAV")!, "sample");
        var request = new SpeakerInferenceRequest(models, [sample], Training: true, Backend: InferenceBackend.Cpu);
        var baseline = await SpeakerWorkerClient.RunAsync(root.Path, request, _ => { }, CancellationToken.None);
        using var encoder = new SpeakerOnnxEncoder(models.EmbeddingPath, InferenceBackend.Cpu);
        var vector = encoder.Embed(sample.ReadAudio(), _ => baseline.Computed!["sample"], new(InferenceBackend.Cpu));
        Assert.Equal(baseline.Computed!["sample"].Length, vector.Length);
    }

    [McpSpeakerRuntimeFact(requireAccelerator: true)]
    public async Task SelectedAcceleratorProducesVerifiedVoiceEmbeddingsAndPreservesCpuIdentity()
    {
        var backend = Enum.Parse<InferenceBackend>(Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_BACKEND")!, true);
        Assert.NotEqual(InferenceBackend.Cpu, backend);
        using var root = new TemporaryWorkbenchDirectory();
        var wave = Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_WAV")!;
        var models = new SpeakerAnalysisModels(Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_SEGMENTATION")!,
            Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_EMBEDDING")!, null, null);
        var sample = new SpeakerVoiceReference(Guid.NewGuid(), "reference", wave, "sample");
        var request = new SpeakerInferenceRequest(models, [sample], Training: true, Backend: backend);
        var baseline = await SpeakerWorkerClient.RunAsync(root.Path, request with { Backend = InferenceBackend.Cpu },
            _ => { }, CancellationToken.None);
        var accelerated = await SpeakerWorkerClient.RunAsync(root.Path, request, _ => { }, CancellationToken.None);
        var embedding = Assert.Single(accelerated.Executions);
        Assert.Equal(SpeakerExecution.EMBEDDING, embedding.Stage);
        embedding.Require(backend);
        Assert.Null(accelerated.ComputeFallbackReason);
        SpeakerOnnxEncoder.RequireAgreement(accelerated.Computed!["sample"], baseline.Computed!["sample"]);

        File.Copy(wave, Path.Combine(root.Path, SpeakerInferenceWorker.INPUT));
        var analysis = await SpeakerWorkerClient.RunAsync(root.Path, request with { Training = false },
            _ => { }, CancellationToken.None);
        Assert.Contains(analysis.Executions, stage => stage.Stage == SpeakerExecution.EMBEDDING && stage.Backend == backend && stage.Verified);
        Assert.Contains(analysis.Executions, stage => stage.Stage == SpeakerExecution.SEGMENTATION && stage.Verified);
        Assert.Null(analysis.ComputeFallbackReason);
        Assert.Empty(Directory.EnumerateDirectories(root.Path, "worker-*"));
    }

    [McpSpeakerRuntimeFact]
    public async Task CachedAndIndependentModelsMatchLiveRecordingsInTheNativeWorker()
    {
        var token = CancellationToken.None;
        using var root = new TemporaryWorkbenchDirectory();
        var wav = Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_WAV")!;
        var embedding = Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_EMBEDDING")!;
        var segmentation = Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_SEGMENTATION")!;
        await using var application = new DesktopApplicationContext(new(root.Path));
        await application.Initialization;
        var store = new SpeakerModelStore(root.Path);
        var package = store.Catalog.Single(item => item.Kind == SpeakerModelKind.EMBEDDING &&
            item.ByteLength == new FileInfo(embedding).Length);
        await store.ImportAsync(package, [embedding], null, token);
        var role = SpeakerVoiceLibraryService.CreateRole("Runtime");
        var library = application.EffectLibrary;
        await library.RegisterVoiceSampleAsync(role, wav, cancellationToken: token);
        SpeakerVoiceProfile ReadRole() => Assert.Single(library.Snapshot.Voices);
        var service = application.VoiceTraining;
        async Task TrainAsync()
        {
            var profile = ReadRole();
            var allocated = GC.GetTotalAllocatedBytes(true);
            var timer = Stopwatch.StartNew();
            service.Start(profile, profile.Samples, package);
            await application.Tasks.DrainAsync(token);
            var status = service.Status(role.Id);
            Assert.True(status?.State == AegiTaskState.Succeeded, status?.ErrorSummary);
            var memory = GC.GetTotalAllocatedBytes(true) - allocated;
            output.WriteLine($"Training v{ReadRole().LastModelVersion} {timer.ElapsedMilliseconds} ms, managed allocations {memory} bytes");
        }

        await TrainAsync();
        Assert.Null(ReadRole().ActiveModelId);
        var first = Assert.Single(ReadRole().Models);
        await TrainAsync();
        Assert.Equal(2, ReadRole().Models.Length);
        Assert.Equal(first.Content.Centroid.ToArray(), ReadRole().Models[1].Content.Centroid.ToArray());
        var cache = application.SpeakerEmbeddings;
        var paths = new SpeakerAnalysisModels(segmentation, embedding, null, null, package.Id);
        async Task<SpeakerInferenceOutput> AnalyzeAsync(SpeakerVoiceProfile voice, string name, bool target = false)
        {
            var timer = Stopwatch.StartNew();
            var directory = Directory.CreateDirectory(Path.Combine(root.Path, name)).FullName;
            File.Copy(wav, Path.Combine(directory, SpeakerInferenceWorker.INPUT));
            var snapshot = await SpeakerVoiceSnapshot.PrepareAsync([voice], package, target, cache, directory, token);
            var request = new SpeakerInferenceRequest(paths, snapshot.References, target ? [role.Id] : null,
                Templates: snapshot.Templates, Cached: snapshot.Batch.Hits);
            var result = await SpeakerWorkerClient.RunAsync(directory, request, _ => { }, token);
            Assert.Contains(result.Executions, stage => stage.Stage == SpeakerExecution.SEGMENTATION && stage.Verified);
            if (result.Computed is { Count: > 0 } vectors)
            {
                await cache.WriteAsync(snapshot.Batch, vectors, token);
            }
            output.WriteLine($"{name} {timer.ElapsedMilliseconds} ms, turns {result.Turns.Count}");
            return result;
        }
        await cache.ClearDiskAsync(root.Path, () => { }, token);
        var live = await AnalyzeAsync(ReadRole(), "live");
        Assert.NotEmpty(live.Turns);
        Assert.Contains(live.Speakers, speaker => speaker.RoleId == role.Id || speaker.SuggestedSpeakerId == role.Id);
        Assert.Equal(first.Content.Embeddings[0].ToArray(), Assert.Single(live.Computed!).Value);
        var cached = await AnalyzeAsync(ReadRole(), "cached");
        Assert.Empty(cached.Computed!);
        var inactive = ReadRole();
        await library.ApplyVoiceModelAsync(role.Id, first.Id, token);
        var active = ReadRole();
        await library.RemoveVoiceSampleAsync(role.Id, active.Samples[0].Sha256, token);
        await cache.ClearDiskAsync(root.Path, () => { }, token);
        Assert.Empty(ReadRole().Samples);
        var path = Path.Combine(root.Path, "model.aegivoice");
        await application.EffectLibraryTransfer.ExportVoiceAsync(ReadRole(), path, cancellationToken: token);
        using var recipient = new EffectLibraryRepository(Path.Combine(root.Path, "recipient"));
        var transfer = EffectLibraryTestFonts.CreateTransfer(recipient);
        var plan = await transfer.AnalyzeImportAsync([path], token);
        await transfer.CommitImportAsync(plan, new Dictionary<int, EffectLibraryImportDecision>
        {
            [Assert.Single(plan.Rows).Index] = EffectLibraryImportDecision.IMPORT
        }, cancellationToken: token);
        var received = Assert.Single(recipient.Snapshot.Voices);
        Assert.Null(received.ActiveModelId);
        Assert.Empty(received.Samples);
        await recipient.ApplyVoiceModelAsync(role.Id, first.Id, token);
        var frozen = await AnalyzeAsync(Assert.Single(recipient.Snapshot.Voices), "model");
        Assert.Empty(frozen.Computed!);
        Assert.All(frozen.Speakers.SelectMany(item => item.SampleEvidence), item =>
        {
            Assert.Equal(first.Id, item.ModelVersionId);
            Assert.False(item.HasOriginalAudio);
        });
        CheckEquivalent(live, cached);
        CheckEquivalent(live, frozen);

        var enrollment = Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_ENROLL");
        var chunk = Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_CHUNK");
        if (File.Exists(enrollment) && File.Exists(chunk))
        {
            paths = paths with { VoxLockEnrollPath = enrollment, VoxLockChunkPath = chunk };
            var rawTarget = await AnalyzeAsync(inactive, "target-live", true);
            var modelTarget = await AnalyzeAsync(active, "target-model", true);
            Assert.NotEmpty(rawTarget.Turns);
            CheckEquivalent(rawTarget, modelTarget);
        }

        var silent = Path.Combine(root.Path, "silence.wav");
        SpeakerWaveFile.Write(silent, new float[SpeakerWaveFile.SAMPLE_RATE * 4]);
        await library.RegisterVoiceSampleAsync(role, silent, new SpeakerVoiceOrigin(SpeakerVoiceOriginKind.FILE, "silence.wav"),
            cancellationToken: token);
        service.Start(ReadRole(), ReadRole().Samples, package);
        await application.Tasks.DrainAsync(token);
        Assert.Equal(AegiTaskState.Failed, service.Status(role.Id)?.State);
        Assert.Contains("silence.wav", service.Status(role.Id)?.ErrorSummary);
        Assert.Equal(first.Id, ReadRole().ActiveModelId);
        Assert.Equal(2, ReadRole().Models.Length);
    }

    private static void CheckEquivalent(SpeakerInferenceOutput first, SpeakerInferenceOutput second)
    {
        Assert.Equal(first.Turns.Select(item => (item.StartSample, item.EndSample, item.Speaker, item.IsOverlap, item.ReviewReason)),
            second.Turns.Select(item => (item.StartSample, item.EndSample, item.Speaker, item.IsOverlap, item.ReviewReason)));
        Assert.Equal(first.Speakers.Select(item => (item.RoleId, item.MatchScore, item.SuggestedSpeakerId, item.IdentitySource)),
            second.Speakers.Select(item => (item.RoleId, item.MatchScore, item.SuggestedSpeakerId, item.IdentitySource)));
        Assert.Equal(first.Speakers.SelectMany(item => item.Candidates)
                .Select(item => (item.RoleId, item.Score, item.SupportingSamples, item.BestSampleScore, item.SupportingClips)),
            second.Speakers.SelectMany(item => item.Candidates)
                .Select(item => (item.RoleId, item.Score, item.SupportingSamples, item.BestSampleScore, item.SupportingClips)));
    }
}
