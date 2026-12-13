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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BothAuditionsUseTheSameSamplesAfterCuttingAStemIntoSentences(bool overlap)
    {
        var directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var original = new float[48_000];
            original[24_001] = 0.6f;
            var separated = new float[16_000];
            separated[8001] = -0.3f;
            SpeakerWaveFile.Write(Path.Combine(directory, SpeakerInferenceWorker.INPUT), original);
            SpeakerWaveFile.Write(Path.Combine(directory, "stem.wav"), separated);
            var range = new MediaTimeRange(new(30), new(33));
            var turns = SpeakerTimingAlignment.Align(
                [new(1, 16_000, 32_000, overlap, overlap ? "overlap_review" : "target_extraction_review", "stem.wav")],
                [new(16_000, 24_001), new(24_001, 32_000)], original.Length, range, directory, targeted: true);
            using var result = new SpeakerAnalysisResult(Guid.NewGuid(), 30_000_000, 33_000_000, directory, [], turns);
            var mixed = Path.Combine(directory, "excerpt-mixed.wav");
            var isolated = Path.Combine(directory, "excerpt-isolated.wav");
            Assert.Equal(2, turns.Count);
            Assert.Equal(new MediaTime(30) + new MediaTime(24_001, 16_000), turns[1].Start);
            await Task.WhenAll(result.WriteExcerptAsync(1, false, mixed, default), result.WriteExcerptAsync(1, true, isolated, default));
            var source = new SpeakerWaveFile(mixed);
            var target = new SpeakerWaveFile(isolated);
            Assert.Equal(7999, source.SampleCount);
            Assert.Equal(source.SampleCount, target.SampleCount);
            Assert.InRange(source.Read(0, 1)[0], 0.59f, 0.61f);
            Assert.InRange(target.Read(0, 1)[0], -0.31f, -0.29f);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task SimultaneousSpeakersKeepSeparateIdentitiesAndAuditionSources()
    {
        var directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            SpeakerWaveFile.Write(Path.Combine(directory, "first.wav"), Enumerable.Repeat(-0.3f, 16_000).ToArray());
            SpeakerWaveFile.Write(Path.Combine(directory, "second.wav"), Enumerable.Repeat(0.3f, 16_000).ToArray());
            SpeakerInferenceTurn[] overlapping =
            [
                new(0, 16_000, 32_000, true, "overlap_review", "first.wav"),
                new(1, 16_000, 32_000, true, "overlap_review", "second.wav")
            ];
            var turns = SpeakerTimingAlignment.Align(overlapping, null, 48_000, new(new(30), new(33)), directory);
            using var result = new SpeakerAnalysisResult(Guid.NewGuid(), 30_000_000, 33_000_000, directory, [], turns);

            Assert.Collection(turns,
                turn => Assert.Equal(("speaker-1", true), (turn.SpeakerId, turn.IsOverlap)),
                turn => Assert.Equal(("speaker-2", true), (turn.SpeakerId, turn.IsOverlap)));
            var first = Path.Combine(directory, "first-excerpt.wav");
            var second = Path.Combine(directory, "second-excerpt.wav");
            await result.WriteExcerptAsync(0, true, first, default);
            await result.WriteExcerptAsync(1, true, second, default);
            Assert.InRange(new SpeakerWaveFile(first).Read(0, 1)[0], -0.31f, -0.29f);
            Assert.InRange(new SpeakerWaveFile(second).Read(0, 1)[0], 0.29f, 0.31f);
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
