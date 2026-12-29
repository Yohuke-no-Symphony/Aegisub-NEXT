using AegiNext.Inference;

namespace AegiNext.Speech.Tests;

public sealed class NemotronPipelineTests
{
    private static readonly SpeakerInferenceRequest request = new(new("", "", null, null), [])
    {
        CamWindows = [new(16, 40), new(80, 96), new(4, 32), new(64, 94)]
    };

    [Fact]
    public void ParallelCamWindowsKeepProbeOrderAndMonotonicProgress()
    {
        var progress = new List<long>();
        var output = SpeakerInferencePipeline.AnalyzeWindows(request, new Source(), Encode, [Encode, Encode],
            (stage, done, total) =>
            {
                Assert.Equal(SpeakerInferencePipeline.REVIEW, stage);
                Assert.Equal(4, total);
                progress.Add(done);
            });
        Assert.Equal([1L, 2, 3, 4], progress);
        Assert.Equal([16f, 80f, 4f, 64f], output.Observations!.Select(item => item.Vector![0]));
        Assert.Equal([24f, 16f, 28f, 30f], output.Observations!.Select(item => item.Vector![1]));
        Assert.Empty(output.Turns);
    }

    [Fact]
    public void SingleCamSessionPreservesDeviceFailureForFallback()
    {
        var error = Assert.Throws<InferenceBackendException>(() =>
            SpeakerInferencePipeline.Analyze(request, new Source(), new Runtime(), "", (_, _, _) => { }));
        Assert.Equal("device lost", error.Message);
    }

    [Fact]
    public void NativeTimelineRequestsDoNotFallThroughToOrdinaryDiarization()
    {
        var timeline = request with { CamWindows = null, Nemotron = true };
        Assert.Throws<NotSupportedException>(() =>
            SpeakerInferencePipeline.Analyze(timeline, new Source(), new Runtime(), "", (_, _, _) => { }));
    }

    [Fact]
    public void ActivityRetainsConcurrentTracksAndClipsToCore()
    {
        var scores = Enumerable.Repeat(-5f, 48 * NemotronActivity.TRACKS).ToArray();
        for (var i = 0; i < 48; i++)
        {
            scores[i * NemotronActivity.TRACKS] = 5;
            if (i is >= 12 and < 24)
            {
                scores[i * NemotronActivity.TRACKS + 7] = 4;
            }
        }
        var intervals = NemotronActivity.Intervals(scores, 1000, 1500, 7000);
        Assert.Equal([(0, 1500L, 7000L), (7, 2920L, 4840L)],
            intervals.Select(i => (i.Speaker, i.StartSample, i.EndSample)));
    }

    private static float[] Encode(float[] pcm) => [pcm[0], pcm.Length];

    private sealed class Source : ISpeakerAudioSource
    {
        public long SampleCount => 100;
        public float[] Read(long start, int count) => Enumerable.Range((int)start, count).Select(i => (float)i).ToArray();
        public (long Start, float[] Pcm) ReadDiarizationWindow(long coreStart, long coreEnd) => throw new NotSupportedException();
    }

    private sealed class Runtime : ISpeakerRuntime
    {
        public float[]? Embed(float[] samples) => throw new InferenceBackendException("device lost");
        public IReadOnlyList<SpeakerActivityInterval> Segment(float[] samples, Action<int, int>? progress) =>
            throw new InvalidOperationException("Unexpected segmentation.");
        public IVoxLockRuntime? VoxLock => null;
    }
}
