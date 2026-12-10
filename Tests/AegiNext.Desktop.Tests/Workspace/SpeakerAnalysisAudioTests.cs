using AegiNext.Core.Timing;
using AegiNext.Desktop.Speech;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class SpeakerAnalysisAudioTests
{
    [Fact]
    public void RepeatedIntervalsFromOneSpeakerDoNotIncreaseSimultaneousSpeakerCount()
    {
        var split = SpeakerActivityMap.Split([new(0, 10, 40, 1), new(0, 20, 60, 1), new(1, 30, 50, 1), new(2, 60, 90, 1)]);
        Assert.Equal([(0, 10L, 30L, false), (0, 30L, 50L, true), (1, 30L, 50L, true), (0, 50L, 60L, false), (2, 60L, 90L, false)],
            split.Select(value => (value.Speaker, value.StartSample, value.EndSample, value.IsOverlap)));
    }

    [Fact]
    public async Task UnseparatedOverlapEmitsReviewWithoutAskingWhisperToTranscribeTheMixture()
    {
        var directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var file = Path.Combine(directory, "original.wav");
            SpeakerWaveFile.Write(file, new float[16_000]);
            var result = new List<SpeakerAnalysisTurn>();
            await SpeakerRecognitionWindow.AppendAsync(result, [new(0, 8000, 16000, true, "speaker_reference_unavailable")],
                new(file), directory, 32_000_000, (_, _, _) => throw new InvalidOperationException(), null, false, default);
            var turn = Assert.Single(result);
            Assert.Equal(32_500_000, turn.StartTimeUs);
            Assert.Equal(33_000_000, turn.EndTimeUs);
            Assert.Equal("speaker_reference_unavailable", turn.ReviewReason);
            Assert.Empty(turn.Text);
            Assert.Null(turn.IsolatedAudioPath);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SpeakerOnlyRecognitionReceivesTheActualStemAndBothAuditionsShareProjectTime(bool overlap)
    {
        var directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var originalPath = Path.Combine(directory, SpeakerInferenceWorker.INPUT);
            SpeakerWaveFile.Write(originalPath, Enumerable.Repeat(0.2f, 48_000).ToArray());
            SpeakerWaveFile.Write(Path.Combine(directory, "stem.wav"), Enumerable.Repeat(-0.3f, 16_000).ToArray());
            var turns = new List<SpeakerAnalysisTurn>();
            async Task<IReadOnlyList<SpeakerRecognizedSegment>> Recognize(string path, MediaTimeRange range, CancellationToken token)
            {
                var pcm = new SpeakerWaveFile(path);
                var sample = new float[1];
                Assert.Equal(1, await pcm.ReadAsync(0, sample, token));
                Assert.InRange(sample[0], -0.31f, -0.29f);
                Assert.Equal(new MediaTime(31), range.Start);
                return [new(31_250_000, 31_750_000, "hello")];
            }
            await SpeakerRecognitionWindow.AppendAsync(turns,
                [new(1, 16_000, 32_000, overlap, overlap ? "overlap_review" : "target_extraction_review", "stem.wav")],
                new(originalPath), directory, 30_000_000,
                Recognize, null, false, default);
            using var result = new SpeakerAnalysisResult(Guid.NewGuid(), 30_000_000, 33_000_000, directory, [], turns);
            var mixed = Path.Combine(directory, "excerpt-mixed.wav");
            var isolated = Path.Combine(directory, "excerpt-isolated.wav");
            await Task.WhenAll(result.WriteExcerptAsync(0, false, mixed, default), result.WriteExcerptAsync(0, true, isolated, default));
            var source = new SpeakerWaveFile(mixed);
            var target = new SpeakerWaveFile(isolated);
            Assert.Equal(8000, source.SampleCount);
            Assert.Equal(source.SampleCount, target.SampleCount);
            Assert.True(source.Read(0, 1)[0] > 0);
            Assert.True(target.Read(0, 1)[0] < 0);
            Assert.Equal("hello", Assert.Single(turns).Text);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
