using AegiNext.Core.Timing;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.Speech;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class SpeakerPrecisionTests
{
    [Fact]
    public void SharedSpeakerWindowsAbsorbCandidateFringesAndPreserveIndependentShortCandidates()
    {
        var windows = SpeakerPrecisionWindows.Plan([new(0, Samples(1), Samples(3.8), false), new(0, Samples(4.2), Samples(6), false)],
            [new(Samples(0.75), Samples(4.05)), new(Samples(4.15), Samples(6.35)), new(Samples(7.2), Samples(7.5))], Samples(10), false);

        Assert.Collection(windows, window =>
        {
            Assert.Equal((Samples(1), Samples(6)), (window.Start, window.End));
            Assert.Equal(0, window.Region.Turn?.Speaker);
            Assert.False(window.Region.Unassigned);
        }, window =>
        {
            Assert.Equal((Samples(7.2), Samples(7.5)), (window.Start, window.End));
            Assert.True(window.Region.Unassigned);
        });
    }

    [Fact]
    public void MostlyUnsupportedLongSpeakerActivityKeepsItsThinCandidateEdgesInReview()
    {
        var windows = SpeakerPrecisionWindows.Plan([new(0, Samples(3), Samples(14), false)],
            [new(Samples(3.2), Samples(4.8)), new(Samples(12.4), Samples(14))], Samples(17), false);

        Assert.True(windows.Length > 1);
        Assert.All(windows, window =>
        {
            Assert.True(window.Region.Unassigned);
            Assert.True(window.Region.ReviewActivity);
        });
        Assert.True(windows[0].Start < Samples(3));
        Assert.True(windows[^1].End > Samples(14));
    }

    [Fact]
    public async Task ContinuousWindowsKeepCandidateGapsAndRecoverUnassignedVoiceOutsideKoumori()
    {
        var directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var path = Path.Combine(directory, "source.wav");
            SpeakerWaveFile.Write(path, Enumerable.Repeat(0.1f, Samples(24)).ToArray());
            var precision = new SpeakerPrecisionAnalysis(new(path), directory, 0,
                new("koumori", null, [new(Samples(3), Samples(5)), new(Samples(6), Samples(8))]), null);
            var results = await precision.AnalyzeAsync(new([], [new(0, Samples(3), Samples(8), false), new(1, Samples(11), Samples(21), false)]),
                (windows, _, _, _, _) =>
                {
                    Assert.All(windows, input =>
                    {
                        var wave = new SpeakerWaveFile(input.AudioPath);
                        Assert.InRange(wave.SampleCount, 1L, Samples(12));
                        Assert.All(wave.Read(0, (int)wave.SampleCount), sample => Assert.InRange(sample, 0.09f, 0.11f));
                    });
                    var recognized = windows.Select(input => (IReadOnlyList<SpeakerRecognizedSegment>)(input.Range.Start < new MediaTime(6)
                        ? [new(3_400_000, 7_400_000, "continuous speech")] : input.Range.Start < new MediaTime(12)
                            ? [new(11_500_000, 13_500_000, "first phrase")] :
                            input.Range.Start < new MediaTime(16) ? [new(15_900_000, 17_100_000, "second phrase")] :
                                [new(19_000_000, 20_700_000, "last phrase")])).ToArray();
                    return Task.FromResult(recognized);
                }, false, _ => { }, default);

            Assert.Equal("speaker-1", Assert.Single(results, turn => turn.Text == "continuous speech").SpeakerId);
            var recovered = results.Where(turn => turn.Text.EndsWith("phrase", StringComparison.Ordinal)).ToArray();
            Assert.Equal(new[] { "first phrase", "second phrase", "last phrase" }, recovered.Select(turn => turn.Text));
            Assert.All(recovered, turn =>
            {
                Assert.Equal(string.Empty, turn.SpeakerId);
                Assert.Equal("speaker_identity_uncertain", turn.ReviewReason);
            });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task EmptyPrimaryResultsRetryInShorterWindowsAndPreserveTheRole()
    {
        var directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var path = Path.Combine(directory, "source.wav");
            SpeakerWaveFile.Write(path, Enumerable.Repeat(0.1f, Samples(10)).ToArray());
            var calls = 0;
            var precision = new SpeakerPrecisionAnalysis(new(path), directory, 0, new("whisper_only", null, null), null);
            var results = await precision.AnalyzeAsync(new([], [new(0, Samples(1), Samples(9), false)]),
                (windows, _, _, _, _) =>
                {
                    if (++calls == 1)
                    {
                        Assert.Single(windows);
                        return Task.FromResult<IReadOnlyList<SpeakerRecognizedSegment>[]>([[]]);
                    }

                    Assert.Equal(2, windows.Count);
                    Assert.All(windows, input => Assert.True(input.Range.Duration <= new MediaTime(7)));
                    return Task.FromResult<IReadOnlyList<SpeakerRecognizedSegment>[]>([[new(1_100_000, 2_300_000, "first")],
                        [new(6_400_000, 8_600_000, "second")]]);
                }, false, _ => { }, default);

            Assert.Equal(2, calls);
            Assert.Equal(new[] { "first", "second" }, results.Select(turn => turn.Text));
            Assert.All(results, turn => Assert.Equal("speaker-1", turn.SpeakerId));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task RepeatedPhraseCoveringAnIndependentTimingCandidateIsRecheckedInItsOwnAudio()
    {
        var directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var path = Path.Combine(directory, "source.wav");
            SpeakerWaveFile.Write(path, Enumerable.Repeat(0.1f, Samples(10)).ToArray());
            var precision = new SpeakerPrecisionAnalysis(new(path), directory, 0,
                new("koumori", null, [new(Samples(1), Samples(3.8)), new(Samples(6), Samples(6.8)), new(Samples(7.1), Samples(8.3))]), null);
            var calls = 0;
            var results = await precision.AnalyzeAsync(new([], [new(0, Samples(0.9), Samples(8.3), false)]),
                (windows, _, _, _, _) =>
                {
                    var input = Assert.Single(windows);
                    if (++calls == 1)
                    {
                        Assert.False(input.PreferDetectedLanguage);
                        return Task.FromResult<IReadOnlyList<SpeakerRecognizedSegment>[]>([[new(1_200_000, 2_500_000, "Read the first sentence."),
                            new(2_500_000, 3_700_000, "And read the next."),
                            new(4_600_000, 6_800_000, "Read the first sentence, and read the next.")]]);
                    }

                    Assert.Equal(new MediaTime(23, 4), input.Range.Start);
                    Assert.Equal(new MediaTime(141, 20), input.Range.End);
                    Assert.True(input.PreferDetectedLanguage);
                    return Task.FromResult<IReadOnlyList<SpeakerRecognizedSegment>[]>([[new(6_010_000, 6_720_000, "Yes")]]);
                }, false, _ => { }, default);

            Assert.Equal(2, calls);
            Assert.Equal(new[] { "Read the first sentence.", "And read the next.", "Yes" }, results.Select(turn => turn.Text));
            Assert.Equal(6_000_000, results[^1].StartTimeUs);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }


    [Fact]
    public async Task DetailedTranscriptUsesAbsoluteTokenTimesAndPhraseBoundaries()
    {
        var directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var path = Path.Combine(directory, "detailed.json");
            await File.WriteAllTextAsync(path, """
                {"transcription":[{"offsets":{"from":100,"to":3000},"text":"第一句。 次の文",
                "tokens":[{"text":"[_BEG_]","t_dtw":-1},
                {"text":"第一句。","offsets":{"from":100,"to":900},"p":0.91,"t_dtw":20},
                {"text":" 次の文","offsets":{"from":1200,"to":2970},"p":0.95,"t_dtw":123}]}]}
                """);

            var recognized = await SpeakerWhisperTranscriptReader.ReadAsync(path, new(new MediaTime(20), new MediaTime(24)), default);
            Assert.Equal(20_200_000L, Assert.Single(recognized).Tokens[0].StartTimeUs);
            Assert.Equal(21_230_000L, Assert.Single(recognized).Tokens[1].StartTimeUs);
            var region = new SpeakerPrecisionRegion(0, Samples(4), null, Unassigned: true);
            var window = new SpeakerPrecisionWindow(region, 0, Samples(4), 0, Samples(4), 0, Samples(4));
            var timing = new SpeakerPrecisionTranscript([new(Samples(0.25), Samples(1.25)), new(Samples(1.25), Samples(3))], 200);

            var lines = timing.Collect(window, recognized, 20_000_000);

            Assert.Equal(new[] { "第一句。", "次の文" }, lines.Select(line => line.Text));
            Assert.Equal(Samples(0.25), lines[0].Start);
            Assert.Equal(Samples(1.25), lines[1].Start);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("large-v3-turbo-q5_0", "large.v3.turbo")]
    [InlineData("large-v2", "large.v2")]
    [InlineData("medium.en-q8_0", "medium.en")]
    [InlineData("local-unverified-family", null)]
    public void AlignmentUsesVerifiedModelFamilies(string modelId, string? expected)
    {
        Assert.Equal(expected, SpeakerWhisperTranscription.AlignmentPreset(new McpSpeechModel(modelId, "", 0, "")));
    }

    private static int Samples(double seconds) => checked((int)(seconds * SpeakerWaveFile.SAMPLE_RATE));
}
