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
            var precision = new SpeakerPrecisionAnalysis(new(file), directory, 32_000_000, new("koumori", null, [new(0, 16000)]), null);
            var result = await precision.AnalyzeAsync(new([], [new(0, 8000, 16000, true, "speaker_reference_unavailable")]),
                (inputs, _, _, _, _) =>
                {
                    var input = Assert.Single(inputs);
                    Assert.Equal(new MediaTime(65, 2), input.Range.End);
                    return Task.FromResult<IReadOnlyList<SpeakerRecognizedSegment>[]>([[new(32_250_000, 32_500_000, "before")]]);
                }, false, _ => { }, default);
            var turn = Assert.Single(result, turn => turn.IsOverlap);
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
            var precision = new SpeakerPrecisionAnalysis(new(originalPath), directory, 30_000_000, new("whisper_only", null, null), null);
            var turns = await precision.AnalyzeAsync(new([], [new(1, 16_000, 32_000, overlap, overlap ? "overlap_review" : "target_extraction_review", "stem.wav")]),
                (inputs, _, _, _, _) =>
                {
                    var input = Assert.Single(inputs);
                    var pcm = new SpeakerWaveFile(input.AudioPath);
                    Assert.InRange(pcm.Read(0, 1)[0], -0.31f, -0.29f);
                    Assert.Equal(new MediaTime(31), input.Range.Start);
                    return Task.FromResult<IReadOnlyList<SpeakerRecognizedSegment>[]>([[new(31_250_000, 31_750_000, "hello")]]);
                }, true, _ => { }, default);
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

    [Fact]
    public async Task SimultaneousSpeakersAreTranscribedFromSeparateStemsAndKeepSeparateIdentities()
    {
        var directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var originalPath = Path.Combine(directory, SpeakerInferenceWorker.INPUT);
            SpeakerWaveFile.Write(originalPath, Enumerable.Repeat(0.8f, 48_000).ToArray());
            SpeakerWaveFile.Write(Path.Combine(directory, "first.wav"), Enumerable.Repeat(-0.3f, 16_000).ToArray());
            SpeakerWaveFile.Write(Path.Combine(directory, "second.wav"), Enumerable.Repeat(0.3f, 16_000).ToArray());
            var precision = new SpeakerPrecisionAnalysis(new(originalPath), directory, 30_000_000, new("whisper_only", null, null), null);
            SpeakerInferenceTurn[] overlapping =
            [
                new(0, 16_000, 32_000, true, "overlap_review", "first.wav"),
                new(1, 16_000, 32_000, true, "overlap_review", "second.wav")
            ];
            var turns = await precision.AnalyzeAsync(new([], overlapping), (inputs, _, _, _, _) =>
            {
                Assert.Equal(2, inputs.Count);
                Assert.Equal(inputs[0].Range, inputs[1].Range);
                Assert.InRange(new SpeakerWaveFile(inputs[0].AudioPath).Read(0, 1)[0], -0.31f, -0.29f);
                Assert.InRange(new SpeakerWaveFile(inputs[1].AudioPath).Read(0, 1)[0], 0.29f, 0.31f);
                return Task.FromResult<IReadOnlyList<SpeakerRecognizedSegment>[]>([[new(31_100_000, 31_700_000, "first")],
                    [new(31_200_000, 31_800_000, "second")]]);
            }, false, _ => { }, default);

            Assert.Collection(turns,
                turn => Assert.Equal(("speaker-1", "first", true), (turn.SpeakerId, turn.Text, turn.IsOverlap)),
                turn => Assert.Equal(("speaker-2", "second", true), (turn.SpeakerId, turn.Text, turn.IsOverlap)));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
