using AegiNext.Core.Timing;
using AegiNext.Desktop.Speech;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class SpeakerPrecisionTests
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;

    [Fact]
    public void AdjacentSentencesStaySeparateAndShortPausesStayEmpty()
    {
        var result = Align([new(0, 81_280, 230_560, false)],
            [new(81_440, 118_560), new(119_840, 162_400), new(162_400, 195_360), new(201_120, 233_760)]);

        Assert.Equal([(81_440L, 118_560L), (119_840L, 162_400L), (162_400L, 195_360L), (201_120L, 233_760L)],
            result.Select(turn => (turn.StartSample, turn.EndSample)));
        Assert.All(result, turn =>
        {
            Assert.Equal("speaker-1", turn.SpeakerId);
            Assert.Null(turn.ReviewReason);
        });
    }

    [Fact]
    public void ASharedCandidateNeverSpansASpeakerChangeOrLosesOverlap()
    {
        SpeakerInferenceTurn[] turns =
        [
            new(1, 3 * RATE, 4 * RATE, false),
            new(0, 2 * RATE, 3 * RATE, true, "overlap_review"),
            new(1, 2 * RATE, 3 * RATE, true, "speaker_reference_unavailable"),
            new(0, RATE, 2 * RATE, false),
            new(2, 4 * RATE, 5 * RATE, false)
        ];

        var result = Align(turns, [new(RATE, 5 * RATE)]);

        Assert.Equal(new[] { "speaker-1", "speaker-1", "speaker-2", "speaker-2", "speaker-3" }, result.Select(turn => turn.SpeakerId));
        Assert.Equal(new long[] { RATE, 2 * RATE, 2 * RATE, 3 * RATE, 4 * RATE }, result.Select(turn => turn.StartSample));
        Assert.All(result, turn => Assert.Equal(RATE, turn.EndSample - turn.StartSample));
        Assert.Equal("overlap_review", result[1].ReviewReason);
        Assert.Equal("speaker_reference_unavailable", result[2].ReviewReason);
        Assert.Null(result[2].IsolatedAudioPath);
    }

    [Theory]
    [InlineData(-160)]
    [InlineData(160)]
    [InlineData(2400)]
    public void CutNearAHandoffDoesNotLeaveAFragmentOfTheOtherSentence(int offset)
    {
        var cut = 2 * RATE + offset;
        var result = Align([new(0, RATE, 2 * RATE, false), new(1, 2 * RATE, 3 * RATE, false)],
            [new(RATE, cut), new(cut, 3 * RATE)]);

        Assert.Equal([("speaker-1", 16_000L, 32_000L), ("speaker-2", 32_000L, 48_000L)],
            result.Select(turn => (turn.SpeakerId, turn.StartSample, turn.EndSample)));
    }

    [Fact]
    public void ShortIndependentActivityInsideACrossingSentenceIsRetained()
    {
        var result = Align([new(0, RATE, 2 * RATE, false), new(1, 2 * RATE, 2 * RATE + 1600, true)],
            [new(RATE, 2 * RATE + 1600)]);

        Assert.Equal(2, result.Count);
        Assert.Equal(("speaker-2", 32_000L, 33_600L), (result[1].SpeakerId, result[1].StartSample, result[1].EndSample));
        Assert.True(result[1].IsOverlap);
    }

    [Fact]
    public void PreservesIndependentMissingActivityAndDoesNotInventTargetVoices()
    {
        SpeakerInferenceTurn[] turns = [new(0, RATE, 2 * RATE, false), new(1, 6 * RATE, 7 * RATE, false)];
        KoumoriAnalysisRange[] candidates = [new(RATE, 2 * RATE), new(3 * RATE, 3 * RATE + 3200)];

        var results = Align(turns, candidates);
        var independent = Assert.Single(results, value => value.SpeakerId.Length == 0);
        Assert.Equal((3L * RATE, 3L * RATE + 3200), (independent.StartSample, independent.EndSample));
        Assert.Equal("speaker_identity_uncertain", independent.ReviewReason);
        Assert.Equal("speaker-2", results[^1].SpeakerId);
        Assert.Null(results[^1].ReviewReason);
        Assert.Equal(2, Align(turns, candidates, targeted: true).Count);
        Assert.Empty(Align([], candidates, targeted: true));
    }

    [Fact]
    public void ExpandedSpeechIsNotAlsoReportedAsUnassigned()
    {
        var result = SpeakerTimingAlignment.Align([new(1, RATE, 2 * RATE, false)], [new(RATE / 4, 2 * RATE + 12_000)],
            3 * RATE, new(new(0), new(3)), string.Empty, maximumSnapMilliseconds: 750);

        var turn = Assert.Single(result);
        Assert.Equal("speaker-2", turn.SpeakerId);
        Assert.Equal((4000L, 44_000L), (turn.StartSample, turn.EndSample));
    }

    [Fact]
    public void AShortCandidateCannotExpandAStemBeyondItsAudio()
    {
        var result = Align([new(1, RATE, 2 * RATE, false, "target_extraction_review", "stem.wav")],
            [new(RATE - 3000, 2 * RATE + 3000)]);

        var turn = Assert.Single(result);
        Assert.Equal((16_000L, 32_000L), (turn.StartSample, turn.EndSample));
        Assert.Equal(RATE, turn.StemStartSample);
    }

    [Fact]
    public void CancelledAlignmentReturnsNoPartialPreview()
    {
        using var lifetime = new CancellationTokenSource();
        lifetime.Cancel();
        Assert.Throws<OperationCanceledException>(() => SpeakerTimingAlignment.Align([], [], RATE, new(new(0), new(1)),
            string.Empty, token: lifetime.Token));
    }

    [Fact]
    public void MissingKoumoriDoesNotMarkReliableActivityForTranscriptionReview()
    {
        var result = Align([new(0, 1, 12_345, false), new(1, 15_432, 20_999, false, "speaker_identity_uncertain")], null);

        Assert.Equal(2, result.Count);
        Assert.Equal((1L, 12_345L), (result[0].StartSample, result[0].EndSample));
        Assert.Null(result[0].ReviewReason);
        Assert.Equal("speaker_identity_uncertain", result[1].ReviewReason);
    }

    [Fact]
    public void RetainsSignificantUncoveredActivityInsidePartiallyTimedSpeech()
    {
        var result = Align([new(0, 3 * RATE, 14 * RATE, false)], [new(3 * RATE, 5 * RATE), new(12 * RATE, 14 * RATE)]);

        Assert.Equal(3, result.Count);
        Assert.Equal((5L * RATE, 12L * RATE), (result[1].StartSample, result[1].EndSample));
        Assert.All(result, turn => Assert.Equal("speaker-1", turn.SpeakerId));
    }

    [Fact]
    public void DuplicateAndOverlappingSlotsDoNotDuplicateSentencesOrCollapseTouchingCuts()
    {
        var result = Align([new(0, 0, 4 * RATE, false)],
            [new(2 * RATE, 4 * RATE), new(0, 2 * RATE), new(RATE, 2 * RATE), new(0, 2 * RATE)]);

        Assert.Equal([(0L, 2L * RATE), (2L * RATE, 4L * RATE)], result.Select(turn => (turn.StartSample, turn.EndSample)));
    }

    [Fact]
    public void LongNonzeroRangesUseOneOriginAndNeverRoundPastTheRequestedEnd()
    {
        var start = new MediaTime(1_234_567, 30);
        var range = new MediaTimeRange(start, start + new MediaTime(1_000_040, 1_000_000));
        var result = SpeakerTimingAlignment.Align([new(0, 1, RATE + 30, false)], null, RATE + 80, range, string.Empty);

        var turn = Assert.Single(result);
        Assert.Equal(start + new MediaTime(1, RATE), turn.Start);
        Assert.Equal(range.End, turn.End);
        Assert.Equal(RATE + 1, turn.EndSample);
        Assert.Equal(0, turn.Index);
    }

    [Fact]
    public void CandidateExtendingBeyondMediaDoesNotShiftASelectedExcerpt()
    {
        var origin = new MediaTime(5400);
        var result = SpeakerTimingAlignment.Align([], [new(-20, RATE), new(2 * RATE, 4 * RATE)], 3 * RATE,
            new(origin, origin + new MediaTime(10)), string.Empty);

        Assert.Equal(2, result.Count);
        Assert.Equal(origin, result[0].Start);
        Assert.Equal(origin + new MediaTime(3), result[1].End);
        Assert.All(result, turn => Assert.NotNull(turn.ReviewReason));
    }

    [Fact]
    public async Task TimingSelectionUsesPrecomputedRangesBeforeAttemptingModelLoadAndFallsBackWithoutWhisper()
    {
        var directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var path = Path.Combine(directory, "input.wav");
            SpeakerWaveFile.Write(path, new float[RATE]);
            var wave = new SpeakerWaveFile(path);
            var request = new SpeakerAnalysisRequest(path, 0, MediaTime.Zero, new(new(0), new(1)), new("", "", null, null), [],
                directory, directory, _ => { });
            var missing = await SpeakerPrecisionTiming.ResolveAsync(request, wave, _ => { }, default);
            Assert.Equal("activity_only", missing.Mode);
            Assert.Equal("koumori_unavailable", missing.FallbackReason);
            var disabled = await SpeakerPrecisionTiming.ResolveAsync(request with { KoumoriModelDirectory = null }, wave, _ => { }, default);
            Assert.Equal("activity_only", disabled.Mode);
            Assert.Null(disabled.FallbackReason);
            KoumoriAnalysisRange[] external = [new(5, 6000)];
            var precalculated = await SpeakerPrecisionTiming.ResolveAsync(request with { PrecomputedRanges = external },
                wave, _ => Assert.Fail("Cached timing must not load a model."), default);
            Assert.Equal("koumori", precalculated.Mode);
            Assert.Same(external, precalculated.Ranges);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static IReadOnlyList<SpeakerAnalysisTurn> Align(IReadOnlyList<SpeakerInferenceTurn> turns,
        IReadOnlyList<KoumoriAnalysisRange>? ranges, bool targeted = false) =>
        SpeakerTimingAlignment.Align(turns, ranges, 30 * RATE, new(new(0), new(30)), string.Empty, targeted: targeted);
}
