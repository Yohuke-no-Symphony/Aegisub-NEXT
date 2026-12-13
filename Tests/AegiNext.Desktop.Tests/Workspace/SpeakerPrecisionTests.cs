using AegiNext.Core.Timing;
using AegiNext.Desktop.Speech;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class SpeakerPrecisionTests
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;

    [Fact]
    public void CompleteSentencesRecoverMissingDiarizationAndKeepTheirOriginalGroup()
    {
        var role = Guid.NewGuid();
        var result = SpeakerTimingAlignment.Align(
            [new(0, 0, RATE, false), new(1, 3 * RATE, 4 * RATE, false)],
            [new(5 * RATE, 7 * RATE), new(0, 4 * RATE)], 8 * RATE, new(new(0), new(8)), "",
            speakers: [Known(0, role), Known(1, role), Known(2, role), Known(3, role)],
            sentenceSpeakers: [2, 3]);

        Assert.Equal(2, result.Count);
        Assert.Equal(("speaker-1", 0L, 4L * RATE), (result[0].SpeakerId, result[0].StartSample, result[0].EndSample));
        Assert.Equal(1, Assert.Single(result[0].CandidateIndices));
        Assert.Equal("speaker-3", result[1].SpeakerId);
        Assert.Equal(0, Assert.Single(result[1].CandidateIndices));
        Assert.All(result, item => Assert.Null(item.ReviewReason));
    }

    [Fact]
    public void ABlockBoundaryAndBriefDuplicateOverlapAreNotSpeakerChanges()
    {
        var role = Guid.NewGuid();
        const int CUT = 180 * RATE;
        var result = SpeakerTimingAlignment.Align(
            [new(0, CUT - RATE, CUT, false), new(1, CUT, CUT + 270, false),
                new(1, CUT + 270, CUT + 5000, true, "target_voice_unverified"),
                new(0, CUT + 270, CUT + 5000, true, "target_voice_unverified"),
                new(1, CUT + 5000, CUT + RATE, false)],
            [new(CUT - RATE, CUT + RATE)], CUT + RATE, new(new(0), new(181)), "",
            speakers: [Known(0, role), Known(1, role), Known(2, role)], sentenceSpeakers: [2]);

        var turn = Assert.Single(result);
        Assert.False(turn.IsOverlap);
        Assert.Equal(((long)CUT - RATE, (long)CUT + RATE), (turn.StartSample, turn.EndSample));
    }

    [Fact]
    public void ConfirmedHandoffOverridesAWholeSentenceVote()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var result = SpeakerTimingAlignment.Align(
            [new(0, 0, RATE, false), new(1, RATE, 2 * RATE, false)],
            [new(0, 2 * RATE)], 2 * RATE, new(new(0), new(2)), "",
            speakers: [Known(0, a), Known(1, b), Known(2, a)], sentenceSpeakers: [2]);

        Assert.Equal(["speaker-1", "speaker-2"], result.Select(item => item.SpeakerId));
        Assert.Equal(RATE, result[0].EndSample);
        Assert.Equal(RATE, result[1].StartSample);
    }

    [Fact]
    public void DistinctAnonymousGroupsWithMultipleCleanExcerptsKeepTheirHandoff()
    {
        var first = new AnalyzedSpeaker("speaker-1", null, "S1", null)
        {
            IdentityIndex = 0,
            EvidenceSamples = 4 * RATE,
            EvidenceCount = 2
        };
        var second = first with { SpeakerId = "speaker-2", IdentityIndex = 1 };
        var result = SpeakerTimingAlignment.Align([new(0, 0, RATE, false), new(1, RATE, 2 * RATE, false)],
            [new(0, 2 * RATE)], 2 * RATE, new(new(0), new(2)), "", speakers: [first, second]);

        Assert.Equal(["speaker-1", "speaker-2"], result.Select(item => item.SpeakerId));
        Assert.All(result, item => Assert.NotNull(item.ReviewReason));
    }

    [Fact]
    public void AStrongSentenceCannotSilentlyReplaceAConflictingGroup()
    {
        var result = SpeakerTimingAlignment.Align([new(0, 0, RATE, false)],
            [new(0, RATE)], RATE, new(new(0), new(1)), "",
            speakers: [Known(0, Guid.NewGuid()), Known(1, Guid.NewGuid())], sentenceSpeakers: [1]);

        Assert.Equal("speaker_identity_conflict", Assert.Single(result).ReviewReason);
    }

    [Fact]
    public void ABriefActivityHitCannotConfirmTheRestOfALongCandidateWithoutSentenceEvidence()
    {
        var result = SpeakerTimingAlignment.Align([new(0, 0, 270, false)],
            [new(0, 3 * RATE)], 3 * RATE, new(new(0), new(3)), "",
            speakers: [Known(0, Guid.NewGuid())]);

        var turn = Assert.Single(result);
        Assert.Equal("speaker_identity_uncertain", turn.ReviewReason);
        Assert.Equal(3 * RATE, turn.EndSample);
    }

    [Fact]
    public void WholeSentenceEvidenceCanSupportTheOriginalGroupButCannotOverrideFailedIsolation()
    {
        var role = Guid.NewGuid();
        var result = SpeakerTimingAlignment.Align(
            [new(0, 0, RATE, false, "speaker_identity_uncertain"),
                new(0, RATE, 2 * RATE, false, "speaker_identity_uncertain"),
                new(0, 2 * RATE, 3 * RATE, false, "target_voice_unverified")],
            [new(0, RATE), new(RATE, 3 * RATE)], 3 * RATE, new(new(0), new(3)), "",
            speakers: [Known(0, role), Known(1, role), Known(2, role)], sentenceSpeakers: [1, 2]);

        Assert.Equal(2, result.Count);
        Assert.Equal("speaker-1", result[0].SpeakerId);
        Assert.Null(result[0].ReviewReason);
        Assert.Equal("target_voice_unverified", result[1].ReviewReason);
    }

    [Fact]
    public void AShortCandidateOnlyJoinsAcrossAGapSupportedByContinuousSpeech()
    {
        var result = Align([new(0, 0, 3 * RATE, false), new(0, 3 * RATE + 800, 3 * RATE + 1000, false)],
            [new(0, 3600), new(4000, 3 * RATE)]);
        Assert.Equal(2, result.Count);
        Assert.Equal((0L, 3L * RATE), (result[0].StartSample, result[0].EndSample));
        Assert.Equal([0, 1], result[0].CandidateIndices);
        Assert.Equal(200, result[1].EndSample - result[1].StartSample);
        Assert.NotNull(result[1].ReviewReason);
    }

    [Fact]
    public void UnidentifiedSoloAndIndependentShortSoundRemainPending()
    {
        var result = SpeakerTimingAlignment.Align([new(0, 0, 2 * RATE, false), new(1, 3 * RATE, 3 * RATE + 270, false)],
            null, 4 * RATE, new(new(0), new(4)), "",
            speakers: [new("speaker-1", null, "Unknown", 0.2), Known(1, Guid.NewGuid())]);
        Assert.Equal(2, result.Count);
        Assert.All(result, item => Assert.NotNull(item.ReviewReason));
    }

    private static AnalyzedSpeaker Known(int index, Guid role) =>
        new(SpeakerInferenceWorker.SpeakerId(index), role, "Known", 0.8) { IdentityIndex = 0 };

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
    public void ABriefBreathInsideOneContinuousDetectionIsNotReadyToApply()
    {
        var result = Align([new(0, 0, 6 * RATE, false)], [new(0, 2 * RATE), new(44_000, 6 * RATE)]);
        Assert.Equal("uncovered_pause", result[1].TimingReason);
        Assert.Equal("speaker_fragment", result[1].ReviewReason);
        Assert.Null(result[2].ReviewReason);
    }

    [Fact]
    public void AVerifiedSoloHeadDoesNotConfirmTheMixedEndOfTheSameSentence()
    {
        var role = Guid.NewGuid();
        AnalyzedSpeaker[] profiles =
        [
            new("speaker-1", null, "A", 0.62) { SuggestedSpeakerId = role },
            new("speaker-2", Guid.NewGuid(), "B", 0.7),
            new("speaker-3", role, "C", 0.71)
        ];
        SpeakerInferenceTurn[] turns =
        [
            new(0, 0, 3 * RATE, false, "speaker_identity_uncertain")
            {
                LocalCandidates = [new(role, "C", 0.64, 0.69, 2, 4)]
            },
            new(0, 3 * RATE, 4 * RATE, true, "overlap_review"),
            new(1, 3 * RATE, 4 * RATE, true, "overlap_review")
        ];
        var result = SpeakerTimingAlignment.Align(turns, [new(0, 4 * RATE)], 4 * RATE, new(new(0), new(4)), "",
            speakers: profiles, sentenceSpeakers: [2]);
        Assert.Equal(3, result.Count);
        Assert.Equal("speaker-3", result[0].SpeakerId);
        Assert.Null(result[0].ReviewReason);
        Assert.All(result.Skip(1), item => Assert.Equal("overlap_review", item.ReviewReason));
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
        Assert.Equal(new MediaTime(658_435_734, RATE), turn.Start);
        Assert.Equal(range.End, turn.End);
        Assert.Equal(RATE + 1, turn.EndSample);
        Assert.Equal(0, turn.Index);
    }

    [Fact]
    public void SelectionDurationIsTheDifferenceOfRoundedAbsoluteSamplePositions()
    {
        var range = new MediaTimeRange(new(4, RATE * 10), new(10_006, RATE * 10));
        var result = SpeakerTimingAlignment.Align([new(0, 0, 1_001, false)], null, 1_001, range, string.Empty);

        var turn = Assert.Single(result);
        Assert.Equal(1_001, turn.EndSample);
        Assert.Equal(range.Start, turn.Start);
        Assert.Equal(range.End, turn.End);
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
