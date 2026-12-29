using System.Diagnostics;
using Xunit.Abstractions;
using AegiNext.Application.Speakers;
using AegiNext.Application.Presets;
using AegiNext.Desktop.Tests.EffectLibrary;
using AegiNext.Application.Tasks;
using AegiNext.Desktop.Inference;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Desktop.Speech;
using AegiNext.Desktop.Startup;
using AegiNext.Inference;
using AegiNext.Core.Timing;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Tests.Workspace;

[Collection("Workspace session")]
public sealed class SpeakerVoiceRuntimeTests(ITestOutputHelper output)
{
    [McpSpeakerRuntimeFact]
    public async Task OverlapWorkerEncodesReferenceAudioAndReturnsSondAndCamScores()
    {
        using var root = new TemporaryWorkbenchDirectory();
        var models = new SpeakerAnalysisModels(SpeakerNemotron.Model,
            Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_EMBEDDING")!, null, null, SpeakerModelCatalog.CAM_PLUS_ID);
        var source = Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_WAV")!;
        File.Copy(source, Path.Combine(root.Path, SpeakerInferenceWorker.INPUT));
        var sample = new SpeakerVoiceReference(Guid.NewGuid(), "reference", source, "sample");
        var training = new SpeakerInferenceRequest(models, [sample], Training: true, Backend: InferenceBackend.Cpu);
        var enrollment = await SpeakerWorkerClient.RunAsync(root.Path, training, _ => { }, CancellationToken.None);
        var center = enrollment.Computed!["sample"];
        Assert.Equal(192, center.Length);
        const int rate = SpeakerWaveFile.SAMPLE_RATE;
        var request = new SpeakerInferenceRequest(models, [], Backend: InferenceBackend.Cpu)
        {
            Mixtures = new([new(null, 1, null, [new(0, 4 * rate)], center)],
                [new(5 * rate, 8 * rate, [0], [0], 0, null, 1)])
        };
        var result = await SpeakerWorkerClient.RunAsync(root.Path, request, _ => { }, CancellationToken.None);
        var scores = Assert.Single(result.Scores!);
        Assert.True(float.IsFinite(Assert.Single(scores.Sond)));
        Assert.True(double.IsFinite(Assert.Single(scores.Cam)));
        Assert.Contains(result.Executions, stage => stage.Stage == SpeakerExecution.SOND && stage.Verified);
    }

    [McpSpeakerRuntimeFact]
    public async Task OnnxFeatureBankPreservesTheNativeVoiceIdentity()
    {
        using var root = new TemporaryWorkbenchDirectory();
        var models = new SpeakerAnalysisModels(SpeakerNemotron.Model,
            Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_EMBEDDING")!, null, null);
        var sample = new SpeakerVoiceReference(Guid.NewGuid(), "reference",
            Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_WAV")!, "sample");
        var request = new SpeakerInferenceRequest(models, [sample], Training: true, Backend: InferenceBackend.Cpu);
        var baseline = await SpeakerWorkerClient.RunAsync(root.Path, request, _ => { }, CancellationToken.None);
        using var encoder = new SpeakerOnnxEncoder(models.EmbeddingPath, InferenceBackend.Cpu);
        var vector = encoder.Embed(sample.ReadAudio(), _ => baseline.Computed!["sample"], new(InferenceBackend.Cpu));
        Assert.Equal(baseline.Computed!["sample"].Length, vector.Length);

        // Fill the reusable batch tensor, then put a short, differently ordered batch through it.
        var audio = sample.ReadAudio();
        const int width = SpeakerTurnWindows.WIDTH;
        var inputs = Enumerable.Range(0, SpeakerTurnWindows.BATCH_SIZE)
            .Select(i => audio[(i * width)..((i + 1) * width)]).ToArray();
        var execution = new SpeakerExecution(InferenceBackend.Cpu);
        float[] Single(float[] samples) => encoder.Embed(samples, _ => throw new InvalidOperationException(), execution);
        var full = encoder.EmbedWindows(inputs, Single, execution);
        var tail = encoder.EmbedWindows([inputs[^1], inputs[0]], Single, execution);
        Assert.Equal(2, tail.Length);
        SpeakerOnnxEncoder.RequireAgreement(tail[0], full[^1]);
        SpeakerOnnxEncoder.RequireAgreement(tail[1], full[0]);
    }

    [McpSpeakerRuntimeFact(requireAccelerator: true)]
    public async Task CamReviewRunsOnSelectedDeviceAndCompletesEvenWithLockedWorkerDirectory()
    {
        var backend = Enum.Parse<InferenceBackend>(Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_BACKEND")!, true);
        using var root = new TemporaryWorkbenchDirectory();
        var wave = Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_WAV")!;
        var models = new SpeakerAnalysisModels(SpeakerNemotron.Model,
            Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_EMBEDDING")!, null, null, "campplus-zh-en");
        var sample = new SpeakerVoiceReference(Guid.NewGuid(), "reference", wave, "sample");
        var request = new SpeakerInferenceRequest(models, [sample], Backend: backend)
        {
            CamWindows = [new(0, 32000), new(32000, 64000), new(64000, 96000)]
        };
        File.Copy(wave, Path.Combine(root.Path, SpeakerInferenceWorker.INPUT));
        var progress = new List<AegiTaskProgress>();
        FileStream? held = null;
        try
        {
            var output = await SpeakerWorkerClient.RunAsync(root.Path, request, item =>
            {
                if (item.Stage != SpeakerInferenceProgress.REVIEW)
                {
                    return;
                }
                progress.Add(item);
                var directory = Directory.EnumerateDirectories(root.Path, "worker-*").Single();
                held ??= File.Open(Path.Combine(directory, "busy.tmp"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }, CancellationToken.None);
            Assert.True(progress.Count >= 2);
            Assert.Equal(request.CamWindows.Count, output.Observations!.Count);
            Assert.Contains(output.Executions, item => item.Stage == SpeakerExecution.EMBEDDING &&
                item.Backend == backend && item.Verified);
            Assert.Null(output.ComputeFallbackReason);
        }
        finally
        {
            held?.Dispose();
        }
    }

    [McpSpeakerRuntimeFact(requireAccelerator: true)]
    public async Task SelectedAcceleratorProducesVerifiedVoiceEmbeddingsAndPreservesCpuIdentity()
    {
        var backend = Enum.Parse<InferenceBackend>(Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_BACKEND")!, true);
        Assert.NotEqual(InferenceBackend.Cpu, backend);
        using var root = new TemporaryWorkbenchDirectory();
        var wave = Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_WAV")!;
        var models = new SpeakerAnalysisModels(SpeakerNemotron.Model,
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
        var analysis = await SpeakerWorkerClient.RunAsync(root.Path, request with { Training = false, CamWindows = [new(0, 32000)] },
            _ => { }, CancellationToken.None);
        Assert.Contains(analysis.Executions, stage => stage.Stage == SpeakerExecution.EMBEDDING && stage.Backend == backend && stage.Verified);
        var activity = await SpeakerWorkerClient.RunAsync(root.Path,
            new(models, [], Backend: InferenceBackend.Cpu) { Nemotron = true }, _ => { }, CancellationToken.None);
        Assert.NotEmpty(activity.ActivityLogits!);
        Assert.Contains(activity.Executions, stage => stage.Stage == SpeakerExecution.SEGMENTATION && stage.Verified);
        Assert.Null(analysis.ComputeFallbackReason);
        Assert.Empty(Directory.EnumerateDirectories(root.Path, "worker-*"));
    }

    [McpSpeakerRuntimeFact(requireKoumori: true)]
    public async Task CachedAndIndependentModelsMatchLiveRecordingsInTheNativeWorker()
    {
        var token = CancellationToken.None;
        using var root = new TemporaryWorkbenchDirectory();
        var wav = Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_WAV")!;
        var embedding = Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_EMBEDDING")!;
        var segmentation = SpeakerNemotron.Model;
        if (McpSpeakerRuntimeFactAttribute.Backend is { } backend)
        {
            await InferencePreferences.SaveAsync(root.Path, InferenceEngine.Speaker, backend, token);
        }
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
        var source = new SpeakerWaveFile(wav);
        var requested = new KoumoriAnalysisRange(0, source.SampleCount);
        await using var analyzer = await KoumoriAnalyzer.LoadAsync(Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_KOUMORI")!, token);
        var timing = SpeakerPrecisionTiming.FromResult(await analyzer.AnalyzeSpeakerTimingAsync(source, requested, null, token),
            requested, Guid.NewGuid(), true);
        var activityCache = new SpeakerNemotronCache();
        async Task<SpeakerAnalysisResult> AnalyzeAsync(SpeakerVoiceProfile voice, string name, bool cached = false)
        {
            var timer = Stopwatch.StartNew();
            var directory = Directory.CreateDirectory(Path.Combine(root.Path, name)).FullName;
            var snapshot = await SpeakerVoiceSnapshot.PrepareAsync([voice], package, true, cache, directory, token);
            if (cached)
            {
                Assert.Equal(first.Content.Embeddings[0].ToArray(), Assert.Single(snapshot.Batch.Hits).Value);
            }
            else
            {
                Assert.Empty(snapshot.Batch.Hits);
            }
            var request = new SpeakerAnalysisRequest(new(MediaTime.Zero, new(source.SampleCount, SpeakerWaveFile.SAMPLE_RATE)),
                paths, snapshot, activityCache, null, directory, _ => { });
            var result = await SpeakerAnalysisEngine.AnalyzeAsync(request, timing, (path, _) =>
            {
                File.Copy(wav, path);
                return Task.CompletedTask;
            }, token);
            Assert.Equal("koumori_joint", result.TimingMode);
            Assert.Null(result.OverlapWarning);
            output.WriteLine($"{name} {timer.ElapsedMilliseconds} ms, turns {result.Turns.Count}");
            return result;
        }
        await cache.ClearDiskAsync(root.Path, () => { }, token);
        using var live = await AnalyzeAsync(ReadRole(), "live");
        Assert.NotEmpty(live.Turns);
        Assert.Contains(live.Executions, stage => stage.Stage == SpeakerExecution.SEGMENTATION && stage.Verified);
        Assert.Contains(live.Speakers, speaker => speaker.RoleId == role.Id || speaker.SuggestedSpeakerId == role.Id);
        using var cached = await AnalyzeAsync(ReadRole(), "cached", cached: true);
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
        using var frozen = await AnalyzeAsync(Assert.Single(recipient.Snapshot.Voices), "model");
        Assert.All(frozen.Speakers.SelectMany(item => item.SampleEvidence), item =>
        {
            Assert.Equal(first.Id, item.ModelVersionId);
            Assert.False(item.HasOriginalAudio);
        });
        CheckEquivalent(live, cached);
        CheckEquivalent(live, frozen);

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

    private static void CheckEquivalent(SpeakerAnalysisResult first, SpeakerAnalysisResult second)
    {
        Assert.Equal(first.Turns.Select(item => (item.StartSample, item.EndSample, item.SpeakerId, item.IsOverlap, item.ReviewReason)),
            second.Turns.Select(item => (item.StartSample, item.EndSample, item.SpeakerId, item.IsOverlap, item.ReviewReason)));
        Assert.Equal(first.Speakers.Select(item => (item.RoleId, item.MatchScore, item.SuggestedSpeakerId, item.IdentitySource)),
            second.Speakers.Select(item => (item.RoleId, item.MatchScore, item.SuggestedSpeakerId, item.IdentitySource)));
        Assert.Equal(first.Speakers.SelectMany(item => item.Candidates)
                .Select(item => (item.RoleId, item.Score, item.SupportingSamples, item.BestSampleScore, item.SupportingClips)),
            second.Speakers.SelectMany(item => item.Candidates)
                .Select(item => (item.RoleId, item.Score, item.SupportingSamples, item.BestSampleScore, item.SupportingClips)));
    }
}
