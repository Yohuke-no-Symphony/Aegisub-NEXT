using System.Reflection;
using System.Security.Cryptography;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Inference;
using AegiNext.Desktop.Koumori;
using AegiNext.Desktop.Settings.Koumori;
using AegiNext.Desktop.Speech;
using AegiNext.Desktop.Workspace;
using AegiNext.Inference;
using AegiNext.Koumori;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Tests.Workspace;

[Collection("Workspace session")]
public sealed class SpeakerTimingRangesTests
{
    [Fact]
    public void TranslatesLateTimingCandidatesToTheExcerptAndClipsAtBothEnds()
    {
        const long rate = KoumoriAnalyzer.SAMPLE_RATE;
        const long second180 = 180 * rate;
        KoumoriSegment[] segments =
        [
            new(second180 - 100, second180 + 23, 1, 0),
            new(second180 + 29, second180 + 47, 1, 0),
            new(second180 + 35, second180 + 53, 1, 1),
            new(second180 + 75, second180 + 101, 1, 0),
            new(second180 + 103, second180 + 105, 1, 0)
        ];
        var request = new MediaTimeRange(new(second180 - 7_991, rate), new(second180 - 7_900, rate));

        var ranges = SpeakerTimingRanges.ToRequestSamples(segments, new(1), new(3, 2), request);

        Assert.Equal([new(0, 14), new(20, 38), new(26, 44), new(66, 91)], ranges);
    }

    [Fact]
    public void ReuseRequiresFullCoverageAndPreservesOriginalIndicesEvenWithEmptySpeech()
    {
        var request = new MediaTimeRange(new(2), new(4));
        var requested = SpeakerTimingRanges.OnProjectGrid(request);
        Assert.Equal(new KoumoriAnalysisRange(32_000, 64_000), requested);
        Assert.False(SpeakerTimingRanges.Covers(new(32_001, 96_000), requested));
        Assert.False(SpeakerTimingRanges.Covers(new(0, 63_999), requested));
        Assert.True(SpeakerTimingRanges.Covers(new(0, 64_000), requested));
        var result = new KoumoriAnalysisResult("id", new(0, 96_000),
            [new(0, 10_000, 1, 0), new(28_000, 45_000, 1, 0), new(52_000, 70_000, 1, 0)], [])
        {
            Executions = [new("encoder", InferenceBackend.CoreML, "CoreMLExecutionProvider", true)]
        };
        var id = Guid.NewGuid();
        var prepared = SpeakerPrecisionTiming.FromResult(result, requested, id, true);
        Assert.Equal(id, prepared.TimingResultId);
        Assert.True(prepared.Reused);
        Assert.Equal(result.Executions, prepared.Executions);
        Assert.False(SpeakerPrecisionTiming.IsModelFailure(new InferenceBackendException("Device unavailable.")));
        Assert.Equal([1, 2], prepared.CandidateIndices);
        Assert.Equal([new KoumoriAnalysisRange(0, 13_000), new(20_000, 32_000)], prepared.Ranges);
        var silent = SpeakerPrecisionTiming.FromResult(result with { Segments = [] }, requested, id, true);
        Assert.Empty(silent.Ranges!);
        Assert.Throws<ArgumentException>(() => SpeakerPrecisionTiming.FromResult(
            result with { Range = new(0, 63_999) }, requested, id, true));
    }

    [Fact]
    public async Task WorkerReadsTheSameSelectedSamplesAsTheFloatTimingSource()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(directory.Path, "worker.wav");
        var samples = new float[75_007];
        samples[6] = 0.75f;
        samples[7] = 0.5f;
        samples[65_542] = -0.5f;
        samples[75_006] = -1;
        var source = new KoumoriTestArrayAudioSource(samples);
        await SpeakerWaveFile.WriteAsync(path, source, new(7, 75_007), null, CancellationToken.None);
        var input = new SpeakerWaveFile(path);
        Assert.Equal(75_000, input.SampleCount);
        Assert.Equal(samples[7..], input.Read(0, 75_000));
    }

    [Theory]
    [InlineData(0, 100_000, 0, 100_000)]
    [InlineData(7, 99_987, 0, 100_000)]
    [InlineData(79_999, 80_005, 15_999, 100_000)]
    [InlineData(7, 9_000, 0, 73_000)]
    public async Task DiarizationSeesRealContextWhileAuditionIsLimitedToTheSelection(
        int start, int end, int windowStart, int windowEnd)
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(directory.Path, "worker.wav");
        var samples = Enumerable.Range(0, 100_000).Select(i => (i % 31_997 - 16_000) / 32768f).ToArray();
        await SpeakerWaveFile.WriteAnalysisInputAsync(path, new KoumoriTestArrayAudioSource(samples),
            new(start, end), null, CancellationToken.None);
        var input = new SpeakerWaveFile(path);
        var (offset, pcm) = input.ReadDiarizationWindow(0, input.SampleCount);
        Assert.Equal(windowStart - start, offset);
        Assert.Equal(samples[windowStart..windowEnd], pcm);
        Assert.Equal(end - start, input.SampleCount);
        Assert.Equal(samples[start..end], input.Read(0, end - start));
        if (input.SampleCount > 10)
        {
            var (innerOffset, innerPcm) = input.ReadDiarizationWindow(4, input.SampleCount - 5);
            var expectedStart = Math.Max(0, start + 4 - 64_000);
            var expectedEnd = Math.Min(samples.Length, end - 5 + 64_000);
            Assert.Equal(expectedStart - start, innerOffset);
            Assert.Equal(samples[expectedStart..expectedEnd], innerPcm);
        }

        input.DeleteDiarizationContext();
        Assert.Equal(path, Assert.Single(Directory.GetFiles(directory.Path)));
        Assert.Equal(samples[start..end], input.ReadDiarizationWindow(0, input.SampleCount).Pcm);
    }

    [Fact]
    public async Task SessionReusesOnlyCurrentResultsThatCoverTheWholeRequest()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var modelDirectory = directory.Path;
        var path = Path.Combine(modelDirectory, "test.wav");
        SpeakerWaveFile.Write(path, new float[KoumoriAnalyzer.SAMPLE_RATE]);
        var manifest = Path.Combine(modelDirectory, "manifest.json");
        await File.WriteAllTextAsync(manifest, "{}");
        var identity = modelDirectory + ":" + Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(manifest)));
        var asset = new ProjectAsset(Guid.NewGuid(), ProjectAssetKind.MEDIA, string.Empty, ExternalPath: path);
        var binding = new ProjectMediaBinding(asset.Id, 0, 1, new(1, 8));
        await using var context = new WorkspaceSessionTestContext(new()
        {
            Width = 160, Height = 90, Assets = [asset], Media = binding
        }, hasAudio: true);
        await context.InitializeAsync();
        var session = context.Session;
        session.ViewModel.Timeline.IsClassicTimingEnabled = false;
        session.ApplicationContext.UpdatePreferences(value => value with
        {
            Koumori = new() { Enabled = true, ModelSource = KoumoriModelSource.MANUAL, ModelDirectory = modelDirectory }
        });
        await session.Controller.OpenAsync(path);
        session.Tick();
        var source = session.CaptureMcpMediaSource();
        var preview = new KoumoriPreview(source.Document, source.ProjectGeneration, source.MediaEpoch, path,
            binding.MediaOrigin, source.Duration, modelDirectory, identity, source.FileLength, source.FileModified,
            new("mock", new(4_000, 12_000), [], []));
        typeof(WorkbenchSession).GetField("speakerTimingPreview", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(session, preview);
        var selection = new MediaTimeRange(new(1, 4), new(3, 4));
        Assert.Same(preview, session.GetSpeakerTimingPreview(source, selection, null));
        Assert.Same(preview, session.GetSpeakerTimingPreview(source, selection, preview.ResultId));
        Assert.Same(preview, session.GetMcpTimingResult(preview.ResultId));

        var full = new MediaTimeRange(MediaTime.Zero, source.Duration);
        Assert.Null(session.GetSpeakerTimingPreview(source, full, null));
        var error = Assert.Throws<McpOperationException>(() => session.GetSpeakerTimingPreview(source, full, preview.ResultId));
        Assert.Equal("timing_result_unavailable", error.Code);
        Assert.Null(session.GetSpeakerTimingPreview(source with { Binding = binding with { MediaOrigin = MediaTime.Zero } }, selection, null));
        Assert.Null(session.GetSpeakerTimingPreview(source with { Binding = binding with { AudioStreamIndex = 0 } }, selection, null));
        await File.WriteAllTextAsync(manifest, "{ }");
        Assert.Null(session.GetSpeakerTimingPreview(source, selection, null));
        Assert.Throws<McpOperationException>(() => session.GetSpeakerTimingPreview(source, selection, preview.ResultId));
        Assert.False(session.IsSpeakerAnalysisRunning);

        await File.WriteAllTextAsync(manifest, "{}");
        Assert.Same(preview, session.GetSpeakerTimingPreview(source, selection, null));
        var previous = session.KoumoriContextToken;
        await InferencePreferences.SaveAsync(session.PreferencesStore.DirectoryPath, InferenceEngine.Koumori,
            InferenceBackend.Cpu, CancellationToken.None);
        session.RefreshKoumoriBackend();
        Assert.True(previous.IsCancellationRequested);
        Assert.False(session.IsKoumoriPreviewContextCurrent(preview));
        Assert.Null(session.GetSpeakerTimingPreview(source, selection, null));
    }
}
