using AegiNext.Application;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Workspace;
using AegiNext.Desktop.Speech;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class SpeakerNemotronTests
{
    private const int RATE = NemotronPlan.RATE;
    private static readonly Guid role = Guid.NewGuid();

    private static NemotronPlan Plan(int[] masks, KoumoriSegment[]? cues = null, int offset = 0,
        KoumoriBoundary[]? peaks = null, SpeakerFrameCoverage? coverage = null)
    {
        var stop = offset + masks.Length * RATE;
        var result = new KoumoriAnalysisResult("test", new(0, stop),
            cues ?? [new(offset, stop, 1, 0)], []) { GenerationPeaks = peaks ?? [] };
        var range = new KoumoriAnalysisRange(offset, stop);
        var timing = SpeakerPrecisionTiming.FromResult(result, range, Guid.NewGuid(), true, coverage);
        var logits = masks.SelectMany(mask => Enumerable.Range(0, 100 * SpeakerNemotron.TRACKS)
            .Select(i => (mask & (1 << (i % SpeakerNemotron.TRACKS))) != 0 ? 3f : -3f)).ToArray();
        return new(logits, timing, range, default);
    }

    private static SpeakerCamObservation Match(double score = .87) =>
        new([1, 0], [new(role, "A", score, score, 2, 2)]);

    private static NemotronIdentities Identities(NemotronPlan plan, params SpeakerCamObservation[] samples)
    {
        Assert.Equal(plan.Windows.Count, samples.Length);
        return new(plan, samples, new SpeakerVoiceIndex([], SpeakerRecognitionPolicy.CamPlus),
            default);
    }

    private static (AnalyzedSpeaker[] Speakers, SpeakerAnalysisTurn[] Turns) Resolve(NemotronPlan plan,
        NemotronIdentities ids, int offset = 0) => new NemotronResolver(plan, ids).Resolve(
            new(new MediaTime(offset, RATE), new MediaTime(plan.Length + offset, RATE)), default);

    [Fact]
    public async Task CoverageUsesMediaOriginAndSurvivesTheTimingCache()
    {
        using var root = new TemporaryWorkbenchDirectory();
        var range = new KoumoriAnalysisRange(RATE + 16, 4 * RATE);
        var cache = new SpeakerTimingCache(root.Path, "demo.wav", 0, 55, DateTime.UnixEpoch,
            MediaTime.Zero, new MediaTime(4), range, "identity", "model", null);
        var data = new byte[600];
        for (var i = 100; i < 200; i++)
        {
            data[2 * i + 1] = 241;
        }
        var coverage = new SpeakerFrameCoverage(RATE, 2, data);
        var source = new KoumoriAnalysisResult("model", range, [new(2 * RATE, 3 * RATE, .99f, 1)], []);
        await cache.WriteAsync(source, coverage, default);
        var hit = Assert.IsType<SpeakerTimingCache.Hit>(await cache.ReadAsync(default));
        Assert.Equal(data, hit.Coverage.Values);
        Assert.True(hit.Coverage.Supports(2 * RATE, 3 * RATE, 1));
        Assert.False(hit.Coverage.Supports(2 * RATE, 3 * RATE, 0));
        Assert.False(hit.Coverage.Supports(range.StartSample, 2 * RATE, 1));
        Assert.False(hit.Coverage.Supports(0, 3 * RATE, 1));
        var timing = SpeakerPrecisionTiming.FromResult(hit.Result, new(2 * RATE, 4 * RATE),
            Guid.NewGuid(), true, hit.Coverage);
        var plan = new NemotronPlan(Enumerable.Repeat(-3f, 200 * SpeakerNemotron.TRACKS).ToArray(),
            timing, new(2 * RATE, 4 * RATE), default);
        Assert.Equal(new KoumoriAnalysisRange(0, RATE), Assert.Single(plan.Windows));
        Assert.Equal(0, Assert.Single(plan.GapProbes(0)));
        Assert.False((coverage with { Values = [255] }).Covers(range));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void GapProbesRequireLocalCoverageAndNoOtherActiveSlot(bool active, bool shared, bool accepted)
    {
        var values = new byte[400];
        for (var i = 0; i < 200; i++)
        {
            values[2 * i] = active ? byte.MaxValue : (byte)0;
            values[2 * i + 1] = shared ? byte.MaxValue : (byte)0;
        }
        var plan = Plan([0, 0], coverage: new(0, 2, values));
        Assert.Single(plan.Windows);
        Assert.Equal(accepted ? 1 : 0, plan.GapProbes(0).Count);
        var observations = plan.Windows.Select(_ => Match()).ToArray();
        var result = Resolve(plan, Identities(plan, observations));
        var turn = Assert.Single(result.Turns);
        Assert.Equal((0L, 2L * RATE), (turn.StartSample, turn.EndSample));
        Assert.False(turn.IsOverlap);
        Assert.Equal("speaker_fragment", turn.ReviewReason);
        Assert.Null(result.Speakers[0].RoleId);
    }

    [Theory]
    [InlineData(0, false, false)]
    [InlineData(1, false, false)]
    [InlineData(1, true, false)]
    [InlineData(1, false, true)]
    public void FinalReviewUsesTheWholeGapAndNeverConfirmsOrEnrolsIt(int expected, bool change, bool named)
    {
        var plan = Plan([1, 1, 0, 1, 1, 0, 1, 1, 0, 0, 0, 0, 0],
            [new(0, 2 * RATE, 1, 0), new(3 * RATE, 5 * RATE, 1, 0),
             new(6 * RATE, 8 * RATE, 1, 0), new(8 * RATE, 13 * RATE, 1, 0)],
            coverage: new(0, 1, Enumerable.Repeat(byte.MaxValue, 1300).ToArray()));
        var a = new SpeakerCamObservation([1, 0], []);
        var sample = named ? Match() : a;
        var ids = Identities(plan, sample, sample, sample, a, a, change ? new([0, 1], []) : a);
        var (speakers, turns) = Resolve(plan, ids);
        var prior = new NemotronSpeakerPrior(plan, ids);
        prior.Apply(expected, speakers, turns, default);
        var gap = Assert.Single(turns, t => t.TimingReason == "nemotron_gap");
        Assert.Equal(2, plan.GapProbes(gap.VoiceProbe).Count);
        Assert.Null(speakers[gap.Index].IdentityIndex);
        prior.ReviewFinal(speakers, turns, default);
        var result = speakers[gap.Index];
        Assert.Equal(!change && !named, result.IsAttached);
        Assert.Equal(change || named ? null : speakers[0].IdentityIndex, result.IdentityIndex);
        Assert.Equal(named ? role : (Guid?)null, result.SuggestedSpeakerId);
        Assert.Null(result.RoleId);
        Assert.Equal("speaker_fragment", turns[gap.Index].ReviewReason);
        Assert.Equal((8L * RATE, 13L * RATE), (gap.StartSample, gap.EndSample));
    }

    [Theory]
    [InlineData(1, 3, false, true)]
    [InlineData(2, 3, false, false)]
    [InlineData(1, 1, false, false)]
    [InlineData(1, 3, true, false)]
    public void SmallGroupsNeedIndependentAgreementAndACompleteRoster(int expected, int size, bool dissent, bool merge)
    {
        var count = 6 + size;
        var plan = Plan(Enumerable.Range(0, count).SelectMany(_ => new[] { 1, 1, 0 }).ToArray(),
            Enumerable.Range(0, count).Select(i => new KoumoriSegment(3 * i * RATE, (3 * i + 2) * RATE, 1, 0)).ToArray());
        var data = Enumerable.Range(0, count).Select(i =>
            new SpeakerCamObservation(i < 3 ? [1f, 0f, 0f, 0f, 0f] : i < 6 ? [.6f, 0f, 0f, 0f, .8f] :
                dissent && i == 8 ? [0f, 1f, 0f, 0f, 0f] :
                [.47f, .68f, .563f * (float)Math.Cos(i * Math.Tau / 3), .563f * (float)Math.Sin(i * Math.Tau / 3), 0f], [])).ToArray();
        var ids = Identities(plan, data);
        var (speakers, turns) = Resolve(plan, ids);
        for (var i = 0; i < count; i++)
        {
            speakers[i] = speakers[i] with { IdentityIndex = i < 6 ? 0 : 6, CenterIndex = i < 6 ? 0 : 6, IsAttached = false };
        }
        var prior = new NemotronSpeakerPrior(plan, ids);
        prior.Apply(expected, speakers, turns, default);
        Assert.NotEqual(speakers[0].IdentityIndex, speakers[6].IdentityIndex);
        prior.ReviewFinal(speakers, turns, default);
        Assert.Equal(merge, speakers[0].IdentityIndex == speakers[6].IdentityIndex);
        Assert.All(speakers, s => Assert.Null(s.RoleId));
        Assert.Throws<OperationCanceledException>(() => prior.ReviewFinal(speakers, turns, new CancellationToken(true)));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void ConflictReviewNeedsAllIndependentSoloWindows(bool overlap, bool different, bool attach)
    {
        var plan = Plan([1, 1, 0, 1, 1, 0, 1, 1, 0, 1, 1, 1, 1, 1, 1, 1, 1],
            [new(0, 2 * RATE, 1, 0), new(3 * RATE, 5 * RATE, 1, 0),
             new(6 * RATE, 8 * RATE, 1, 0), new(9 * RATE, 17 * RATE, 1, 0)]);
        var a = new SpeakerCamObservation([1, 0], []);
        var ids = Identities(plan, a, a, a, a, different ? new([0, 1], []) : a);
        var (speakers, turns) = Resolve(plan, ids);
        Assert.Equal(4, turns.Length);
        turns[3] = turns[3] with { ReviewReason = "speaker_identity_conflict", IsOverlap = overlap };
        speakers[3] = speakers[3] with { IdentityIndex = null, CenterIndex = null, IdentitySource = "unassigned" };
        var prior = new NemotronSpeakerPrior(plan, ids);
        prior.Apply(1, speakers, turns, default);
        prior.ReviewFinal(speakers, turns, default);
        Assert.Equal(attach, speakers[3].IsAttached);
        Assert.Equal(attach ? speakers[0].IdentityIndex : null, speakers[3].IdentityIndex);
        Assert.Null(speakers[3].RoleId);
        Assert.Equal("speaker_identity_conflict", turns[3].ReviewReason);
        Assert.Equal((9L * RATE, 17L * RATE), (turns[3].StartSample, turns[3].EndSample));
    }

    [Fact]
    public void TrackSwitchPreservesCandidateAndSelectionOrigin()
    {
        var plan = Plan([1, 1, 2, 2], [new(0, RATE, 1, 0), new(RATE, 5 * RATE, 1, 0)], RATE);
        var result = Resolve(plan, Identities(plan, new([1, 0], []), new([0, 1], [])), RATE);
        Assert.Equal(2, result.Turns.Length);
        Assert.Equal(2 * RATE, result.Turns[0].EndSample);
        Assert.Equal(3_000_000, result.Turns[1].StartTimeUs);
        Assert.All(result.Turns, turn =>
        {
            Assert.Equal(1, Assert.Single(turn.CandidateIndices));
            Assert.Equal("joint_split", turn.TimingReason);
        });
    }

    [Fact]
    public void MultipleCuesOnOneProbeAreNotIndependentVotes()
    {
        var plan = Plan([1, 1, 1], [new(0, RATE, 1, 0), new(RATE, 3 * RATE, 1, 0)]);
        var result = Resolve(plan, Identities(plan, Match()));
        Assert.All(result.Speakers, speaker =>
        {
            Assert.Null(speaker.RoleId);
            Assert.Equal(role, speaker.SuggestedSpeakerId);
        });
        var anonymous = Resolve(plan, Identities(plan, new SpeakerCamObservation([1, 0], [])));
        Assert.All(anonymous.Speakers, s => Assert.Equal(0, s.IdentityIndex));
    }

    [Fact]
    public void NoSpeechRetainsTimingButNeverConfirmsNamesFromHoles()
    {
        var plan = Plan([0, 0, 0, 0], [new(0, 2 * RATE, 1, 0), new(2 * RATE, 4 * RATE, 1, 0)]);
        var result = Resolve(plan, Identities(plan, Match(), Match()));
        Assert.Equal(2, result.Turns.Length);
        Assert.All(result.Turns, turn => Assert.Equal("nemotron_gap", turn.TimingReason));
        Assert.All(result.Speakers, speaker => Assert.Null(speaker.RoleId));
    }

    [Fact]
    public void OverlapHasNoEnrollmentWindowAndCannotInheritTheSoloName()
    {
        var plan = Plan([1, 1, 3, 3, 1, 1]);
        var result = Resolve(plan, Identities(plan, Match(), Match()));
        Assert.Equal(2, result.Turns.Length);
        Assert.Equal((0L, 6L * RATE), (result.Turns[0].StartSample, result.Turns[0].EndSample));
        Assert.Equal((2L * RATE, 4L * RATE), (result.Turns[1].StartSample, result.Turns[1].EndSample));
        Assert.Equal(role, result.Speakers[0].RoleId);
        Assert.True(result.Turns[1].IsOverlap);
        Assert.Null(result.Speakers[1].RoleId);
        Assert.Equal("speaker_overlap", result.Turns[1].ReviewReason);
        Assert.Null(result.Turns[1].SuggestedSpeakerId);
    }

    [Fact]
    public void AShortVoiceCannotReattachAcrossSimultaneouslyActiveChannels()
    {
        var plan = Plan([1, 1, 1, 3, 2]);
        var sample = new SpeakerCamObservation([1, 0], []);
        var result = Resolve(plan, Identities(plan, sample, sample));
        Assert.Equal(2, result.Turns.Length);
        Assert.Equal(4 * RATE, result.Turns[0].EndSample);
        Assert.Equal(3 * RATE, result.Turns[1].StartSample);
        Assert.NotNull(result.Speakers[0].IdentityIndex);
        Assert.True(result.Turns[1].IsOverlap);
        Assert.Null(result.Speakers[1].IdentityIndex);
    }

    [Fact]
    public void ANameSeenOnlyOutsideTimingCandidatesCannotPromoteAWeakCandidate()
    {
        var plan = Plan([1, 1, 0, 1, 1, 0, 1, 1, 0, 1, 1], [new(9 * RATE, 11 * RATE, 1, 0)]);
        var result = Resolve(plan, Identities(plan, Match(), Match(), Match(), Match(.53)));
        Assert.All(result.Speakers, speaker => Assert.Null(speaker.RoleId));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void PartialOverlapSurvivesVerificationPreviewAndProjectApply(int middleMask)
    {
        var plan = Plan([1, middleMask, 2],
            [new(0, RATE, 1, 1), new(RATE, 3 * RATE, 1, 0), new(2 * RATE, 4 * RATE, 1, 1)], RATE);
        Assert.Equal(new KoumoriAnalysisRange[] { new(0, RATE), new(2 * RATE, 3 * RATE) }, plan.Windows);
        var (speakers, turns) = Resolve(plan, Identities(plan, new([1, 0], []), new([0, 1], [])), RATE);
        Assert.Equal(new[] { 1, 2 }, turns.Select(t => Assert.Single(t.CandidateIndices)));
        Assert.All(speakers, s => Assert.Equal(RATE, s.EvidenceSamples));
        Assert.All(turns, t => Assert.True(t.IsOverlap));
        using var root = new TemporaryWorkbenchDirectory();
        using var result = new SpeakerAnalysisResult(Guid.NewGuid(), 1_000_000, 4_000_000,
            Path.Combine(root.Path, "preview"), speakers, turns) { TimingMode = "koumori_joint" };
        ProjectSpeaker[] profiles = [new() { Name = "A" }, new() { Name = "B" }];
        var preview = SpeakerAnalysisPreview.Create(result, new(new(1), new(4)), profiles.ToDictionary(x => x.Id));
        var confirmed = preview.Turns.Select((t, i) => t.Assign(profiles[i].Id, true)).ToArray();
        Assert.All(confirmed, t => Assert.True(t.CanApply));
        var project = ProjectEditingOperations.AddSpeakerSubtitles(new(), profiles, confirmed.Select(t =>
            new SubtitleLine { Id = t.Id, Start = t.Start, End = t.End, Text = t.Text, SpeakerId = t.SpeakerId }).ToArray());
        var lines = project.Subtitles.OrderBy(t => t.Start).ToArray();
        Assert.Equal(2, lines.Length);
        Assert.Equal((new MediaTime(1), new MediaTime(3)), (lines[0].Start, lines[0].End));
        Assert.Equal((new MediaTime(2), new MediaTime(4)), (lines[1].Start, lines[1].End));
    }

    [Fact]
    public void NestedAndCoincidentCuesKeepTheirAxesEvenOnOneContinuousTrack()
    {
        var plan = Plan([1, 1, 1, 1, 1, 1], [new(0, 6 * RATE, 1, 0),
            new(2 * RATE, 4 * RATE, 1, 1), new(2 * RATE, 4 * RATE, 1, 2)]);
        Assert.Equal(new KoumoriAnalysisRange[] { new(0, 2 * RATE), new(4 * RATE, 6 * RATE) }, plan.Windows);
        var (speakers, turns) = Resolve(plan, Identities(plan, Match(), Match()));
        Assert.Equal(new[] { 0, 1, 2 }, turns.Select(t => Assert.Single(t.CandidateIndices)));
        Assert.Equal(6 * RATE, turns[0].EndSample);
        Assert.Equal(role, speakers[0].RoleId);
        Assert.Equal(4 * RATE, speakers[0].EvidenceSamples);
        Assert.All(turns.Skip(1), t =>
        {
            Assert.Equal((2L * RATE, 4L * RATE), (t.StartSample, t.EndSample));
            Assert.Null(t.SuggestedSpeakerId);
            Assert.Empty(t.LocalCandidates);
            Assert.Equal("speaker_overlap", t.ReviewReason);
        });
    }

    [Theory]
    [InlineData(1, 6, 4)]
    [InlineData(2, 4, 6)]
    public void SingleCandidateRetainsBothTrajectoriesThroughProjectApply(int lastMask, int firstEnd, int nextEnd)
    {
        var plan = Plan([1, 1, 3, 3, lastMask, lastMask]);
        var (speakers, turns) = Resolve(plan, Identities(plan, Match(),
            lastMask == 1 ? Match() : new SpeakerCamObservation([0, 1], [])));
        Assert.Equal(2, turns.Length);
        Assert.All(turns, t =>
        {
            Assert.True(t.IsOverlap);
            Assert.Equal(0, Assert.Single(t.CandidateIndices));
        });
        using var root = new TemporaryWorkbenchDirectory();
        using var result = new SpeakerAnalysisResult(Guid.NewGuid(), 0, 6_000_000,
            Path.Combine(root.Path, "preview"), speakers, turns) { TimingMode = "koumori_joint" };
        ProjectSpeaker[] profiles = [new() { Id = role, Name = "A" }, new() { Name = "B" }];
        var preview = SpeakerAnalysisPreview.Create(result, new(new(0), new(6)), profiles.ToDictionary(x => x.Id));
        if (lastMask == 1)
        {
            Assert.True(preview.Turns[0].CanApply);
            Assert.False(preview.Turns[1].CanApply);
            Assert.Null(preview.Turns[1].SuggestedSpeakerId);
        }
        var confirmed = preview.Turns.Select((t, i) => t.CanApply ? t : t.Assign(profiles[i].Id, true));
        var project = ProjectEditingOperations.AddSpeakerSubtitles(new(), profiles, confirmed.Select(t =>
            new SubtitleLine { Id = t.Id, Start = t.Start, End = t.End, Text = t.Text, SpeakerId = t.SpeakerId }).ToArray());
        var first = Assert.Single(project.Subtitles, line => line.SpeakerId == role);
        var next = Assert.Single(project.Subtitles, line => line.SpeakerId == profiles[1].Id);
        Assert.Equal((new MediaTime(0), new MediaTime(firstEnd)), (first.Start, first.End));
        Assert.Equal((new MediaTime(2), new MediaTime(nextEnd)), (next.Start, next.End));
    }

    [Fact]
    public void DisagreeingOuterSidesKeepFullSpanForReview()
    {
        var plan = Plan([1, 1, 3, 2, 2], [new(0, 5 * RATE, 1, 0), new(2 * RATE, 3 * RATE, 1, 1)]);
        var (speakers, turns) = Resolve(plan, Identities(plan, new([1, 0], []), new([0, 1], [])));
        Assert.Equal(2, turns.Length);
        Assert.Equal("speaker_identity_conflict", turns[0].ReviewReason);
        Assert.Equal(5 * RATE, turns[0].EndSample);
        Assert.All(speakers, s => Assert.Null(s.RoleId));
    }

    [Fact]
    public void OverlapChainSubtractsAllIntersectionsAndDoesNotCountTouchingEdges()
    {
        var plan = Plan([1, 1, 1, 1, 1, 1, 1, 1], [new(0, 3 * RATE, 1, 0), new(2 * RATE, 5 * RATE, 1, 1),
            new(4 * RATE, 7 * RATE, 1, 0), new(7 * RATE, 8 * RATE, 1, 1)]);
        Assert.Equal(new KoumoriAnalysisRange[] { new(0, 2 * RATE), new(3 * RATE, 4 * RATE),
            new(5 * RATE, 7 * RATE), new(7 * RATE, 8 * RATE) }, plan.Windows);
        var result = Resolve(plan, Identities(plan, Match(), Match(), Match(), Match()));
        Assert.Equal(4, result.Turns.Length);
        Assert.All(result.Turns.Take(3), t => Assert.Equal("speaker_identity_conflict", t.ReviewReason));
        Assert.False(result.Turns[3].IsOverlap);
    }

    [Fact]
    public void DistinctVoicesCanBeConfirmedOnTheirOriginalOverlappingCues()
    {
        var other = Guid.NewGuid();
        var b = new SpeakerCamObservation([0, 1], [new(other, "B", .91, .91, 3, 3)]);
        var plan = Plan([1, 1, 3, 2, 2, 0, 1, 1, 0, 2, 2],
            [new(0, 3 * RATE, 1, 0), new(2 * RATE, 5 * RATE, 1, 1),
                new(6 * RATE, 8 * RATE, 1, 0), new(9 * RATE, 11 * RATE, 1, 1)]);
        var (speakers, turns) = Resolve(plan, Identities(plan, Match(), b, Match(), b));
        Assert.Equal(role, speakers[0].RoleId);
        Assert.Equal(other, speakers[1].RoleId);
        Assert.All(turns.Take(2), t => { Assert.True(t.IsOverlap); Assert.Null(t.ReviewReason); });
        Assert.Equal(3 * RATE, turns[0].EndSample);
        Assert.Equal(2 * RATE, turns[1].StartSample);
    }

    [Fact]
    public void NestedReplyUsesSeparateSessionReferencesAndExcludesTheRegisteredOuterVoice()
    {
        var plan = Plan([2, 2, 0, 2, 2, 0, 1, 1, 3, 3, 1, 1],
            [new(0, 2 * RATE, 1, 0), new(3 * RATE, 5 * RATE, 1, 0),
                new(6 * RATE, 12 * RATE, 1, 0), new(8 * RATE, 10 * RATE, 1, 1)]);
        var guest = new SpeakerCamObservation([0, 1], []);
        var ids = Identities(plan, guest, guest, Match(), Match());
        var (speakers, turns) = Resolve(plan, ids);
        var registered = new SpeakerVoiceReference(role, "A", "enrolled.wav", CanUseVoxLock: true);
        var library = new SpeakerVoiceIndex([new(registered, [1, 0])],
            SpeakerRecognitionPolicy.CamPlus);
        var batch = NemotronExtractionPlan.Create(plan, ids, library, speakers, turns, default);
        Assert.Equal(2, batch.Voices.Length);
        Assert.Equal("enrolled.wav", Assert.Single(batch.Voices, v => v.Role == role).AudioPath);
        var target = Assert.Single(batch.Targets);
        var candidate = Assert.Single(target.References);
        var voice = batch.Voices[candidate];
        Assert.Null(voice.Role);
        Assert.Equal(speakers[0].IdentityIndex, voice.Group);
        Assert.Equal(2, voice.Clips.Length);
        Assert.All(voice.Clips, clip => Assert.True(clip.EndSample <= 5 * RATE));
        var stem = new SpeakerInferenceTurn(target.Turn, target.Start, target.End, true, StemFile: "guest.wav")
            { ExtractedReference = candidate };
        batch.Apply("review", [stem], speakers, turns);
        Assert.Equal(voice.Group, speakers[3].IdentityIndex);
        Assert.Equal(8 * RATE, turns[3].StemStartSample);
        Assert.Equal(10 * RATE, turns[3].EndSample);
        Assert.Equal("speaker_overlap", turns[3].ReviewReason);
        Assert.Equal(12 * RATE, turns[2].EndSample);
        Assert.Equal(role, speakers[2].RoleId);
    }

    [Fact]
    public void MixturesSplitAtEveryChangeOfOwnersAndNeverIncludeSoloEdges()
    {
        var plan = Plan([1, 3, 7, 5, 4],
            [new(0, 4 * RATE, 1, 0), new(RATE, 3 * RATE, 1, 1), new(2 * RATE, 5 * RATE, 1, 2)]);
        var result = Resolve(plan, Identities(plan, Match(), Match()));
        var windows = NemotronMixturePlan.Intersections(plan, result.Turns).ToArray();
        Assert.Equal(3, windows.Length);
        Assert.Equal(new[] { 0, 1 }, windows[0].Turns);
        Assert.Equal(new[] { 0, 1, 2 }, windows[1].Turns);
        Assert.Equal(new[] { 0, 2 }, windows[2].Turns);
        foreach (var (i, w) in windows.Index())
        {
            Assert.Equal(((i + 1L) * RATE, (i + 2L) * RATE), (w.Start, w.End));
        }
    }

    [Fact]
    public void OneCueUsesAcousticOverlapOnlyAndKeepsShortInterruptions()
    {
        var plan = Plan([1, 3, 1]);
        SpeakerAnalysisTurn[] turns = [new(0, "A", RATE / 2, 3 * RATE, new(1), new(3), true, "speaker_overlap", null)];
        var only = Assert.Single(NemotronMixturePlan.Intersections(plan, turns));
        Assert.Equal((1L * RATE, 2L * RATE), (only.Start, only.End));
        var nested = new SpeakerAnalysisTurn(1, "B", RATE, RATE + RATE / 5, new(1), new(6, 5), true, "speaker_overlap", null);
        var windows = NemotronMixturePlan.Intersections(plan, [turns[0], nested]).ToArray();
        Assert.Equal(2, windows.Length);
        Assert.Equal(RATE / 5, windows[0].End - windows[0].Start);
        Assert.Equal(new[] { 0, 1 }, windows[0].Turns);
        Assert.Equal(windows[0].End, windows[1].Start);
        Assert.Equal(2 * RATE, windows[1].End);
    }

    [Theory]
    [InlineData(.85, .74, .90, 1, true)]
    [InlineData(.85, .74, .20, 1, false)]
    [InlineData(.85, .74, .90, 0, false)]
    [InlineData(.85, .23, .90, 1, false)]
    [InlineData(.52, .74, .90, 1, false)]
    public void MixtureScoresExcludeTheKnownSpeakerAndNeverAutoApply(double sond, double cam,
        double anchor, double activity, bool accepted)
    {
        var other = Guid.NewGuid();
        var plan = new NemotronMixturePlan([new(role, null, "a", [], [1, 0]),
            new(other, null, "b", [], [0, 1]), new(null, 7, null, [], [0, 1])],
            [new(RATE, RATE + RATE / 5, [0, 1], [0, 1, 2], 1, 1, activity)]);
        AnalyzedSpeaker[] speakers = [new("A", role, "A", .9) { IdentityIndex = 0 },
            new("B", null, "", null) { IdentitySource = "unassigned" }];
        SpeakerAnalysisTurn[] turns = [new(0, "A", 0, RATE * 3, new(0), new(3), true, null, null),
            new(1, "B", RATE, RATE + RATE / 5, new(1), new(6, 5), true, "speaker_overlap", null)];
        plan.Apply([new([(float)anchor, (float)sond, .35f], [.91, cam, .37])], speakers, turns);
        Assert.Equal(role, speakers[0].RoleId);
        Assert.Empty(turns[0].OverlapEvidence);
        Assert.DoesNotContain(Assert.Single(turns[1].OverlapEvidence).Candidates, c => c.Role == role);
        Assert.Equal(accepted ? other : (Guid?)null, turns[1].SuggestedSpeakerId);
        Assert.Equal("speaker_overlap", turns[1].ReviewReason);
        Assert.Null(speakers[1].RoleId);
    }

    [Theory]
    [InlineData(.64, 2)]
    [InlineData(.33, 1)]
    public void AuditionKeepsTheTopActivityAndAllowsOneStrongVoiceAlternative(double cam, int second)
    {
        var plan = new NemotronMixturePlan([new(null, 7, null, [], [1, 0]), new(null, 8, null, [], [0, 1]),
            new(role, null, "ref.wav", [], [1, 1])], [new(RATE, RATE * 2, [0], [0, 1, 2], 0, null, 1)]);
        AnalyzedSpeaker[] speakers = [new("A", null, "", null) { IdentitySource = "unassigned" }];
        SpeakerAnalysisTurn[] turns = [new(0, "A", RATE, RATE * 2, new(1), new(2), true, "speaker_overlap", null)];
        plan.Apply([new([.97f, .84f, .56f], [.32, .28, cam])], speakers, turns);
        var target = Assert.Single(NemotronExtractionPlan.Create(plan, speakers, turns).Targets);
        Assert.Equal(new[] { 0, second }, target.References);
        Assert.True(target.AuditionOnly);
        Assert.Null(turns[0].SuggestedSpeakerId);
    }

    [Fact]
    public void CoincidentUnknownCuesCannotBeOrderedByScores()
    {
        var plan = Plan([3, 3], [new(0, 2 * RATE, 1, 0), new(0, 2 * RATE, 1, 1)]);
        var ids = Identities(plan);
        var (speakers, turns) = Resolve(plan, ids);
        var voice = new SpeakerVoiceReference(role, "A", "a.wav", CanUseVoxLock: true);
        var library = new SpeakerVoiceIndex([new(voice, [1, 0])],
            SpeakerRecognitionPolicy.CamPlus);
        var batch = NemotronMixturePlan.Create(plan, ids, library, speakers, turns, default);
        Assert.Null(Assert.Single(batch.Windows).Target);
        batch.Apply([new([.999f], [.9])], speakers, turns);
        Assert.All(turns, t =>
        {
            Assert.Null(t.SuggestedSpeakerId);
            Assert.False(Assert.Single(t.OverlapEvidence).UniqueTarget);
        });
        Assert.Empty(NemotronExtractionPlan.Create(batch, speakers, turns).Targets);
    }

    [Fact]
    public async Task AuditionUsesOnlyTheIntersectionWhileOriginalPlaybackKeepsTheFullCue()
    {
        using var root = new TemporaryWorkbenchDirectory();
        var directory = Directory.CreateDirectory(Path.Combine(root.Path, "review")).FullName;
        var plan = new NemotronExtractionPlan([new(role, null, "ref.wav", [], [1, 0])],
            [new(0, RATE, 2 * RATE, [0], AuditionOnly: true)]);
        AnalyzedSpeaker[] speakers = [new("A", null, "", null) { IdentitySource = "unassigned" }];
        SpeakerAnalysisTurn[] turns = [new(0, "A", 0, 3 * RATE, new(0), new(3), true, "speaker_overlap", null)];
        SpeakerWaveFile.Write(Path.Combine(directory, "source.wav"), new float[3 * RATE]);
        SpeakerWaveFile.Write(Path.Combine(directory, "one.wav"), new float[RATE]);
        plan.Apply(directory, [new(0, RATE, 2 * RATE, true, StemFile: "one.wav") { ExtractedReference = 0 }], speakers, turns);
        using var result = new SpeakerAnalysisResult(Guid.NewGuid(), 0, 3_000_000, directory, speakers, turns);
        Assert.Null(turns[0].SuggestedSpeakerId);
        var stem = Path.Combine(root.Path, "stem.wav");
        var mix = Path.Combine(root.Path, "mix.wav");
        await result.WriteExcerptAsync(0, true, stem, default);
        await result.WriteExcerptAsync(0, false, mix, default);
        Assert.Equal(RATE, new SpeakerWaveFile(stem).SampleCount);
        Assert.Equal(3 * RATE, new SpeakerWaveFile(mix).SampleCount);
        Assert.Equal((0L, 3L * RATE), (turns[0].StartSample, turns[0].EndSample));
    }

    [Fact]
    public void ConfusableRosterCandidatesRemainUnassigned()
    {
        var plan = Plan([1, 1, 1, 1, 1, 1]);
        var sample = new SpeakerCamObservation([1, 0],
            [new(role, "A", .83, .84, 5, 6), new(Guid.NewGuid(), "B", .81, .87, 5, 6)]);
        var result = Resolve(plan, Identities(plan, sample, sample));
        Assert.Equal("speaker_identity_conflict", Assert.Single(result.Turns).ReviewReason);
        Assert.Null(Assert.Single(result.Speakers).RoleId);
    }

    [Fact]
    public void WeakNameSuggestionDoesNotEraseOtherAnonymousReferences()
    {
        var plan = Plan([1, 1, 0, 1, 1, 0, 1, 1],
            [new(0, 2 * RATE, 1, 0), new(3 * RATE, 5 * RATE, 1, 0), new(6 * RATE, 8 * RATE, 1, 0)]);
        var result = Resolve(plan, Identities(plan, new([1, 0], []), Match(.62), new([1, 0], [])));
        Assert.Equal(0, result.Speakers[0].IdentityIndex);
        Assert.Null(result.Speakers[1].RoleId);
        Assert.Equal(0, result.Speakers[2].IdentityIndex);
    }

    [Fact]
    public void WeakRosterHitCanStillUseAnAnonymousCenter()
    {
        var plan = Plan([1, 1, 0, 1, 1, 0, 1, 1],
            [new(0, 2 * RATE, 1, 0), new(3 * RATE, 5 * RATE, 1, 0), new(6 * RATE, 8 * RATE, 1, 0)]);
        var result = Resolve(plan, Identities(plan, new([1, 0], []), Match(.62), new([1, 0], [])));
        var middle = result.Speakers[1];
        Assert.Equal("anonymous", middle.IdentitySource);
        Assert.Equal(0, middle.IdentityIndex);
        Assert.Equal(role, middle.SuggestedSpeakerId);
        Assert.Null(middle.RoleId);
        Assert.Equal("speaker_identity_uncertain", result.Turns[1].ReviewReason);
    }

    [Fact]
    public void KnownModesHaveSeparateReviewGroupsAndOneIdentity()
    {
        var plan = Plan([1, 1, 0, 1, 1, 0, 1, 1, 0, 1, 1],
            Enumerable.Range(0, 4).Select(i => new KoumoriSegment(i * 3 * RATE, (i * 3 + 2) * RATE, 1, 0)).ToArray());
        var other = Match() with { Vector = [0, 1] };
        var (speakers, turns) = Resolve(plan, Identities(plan, Match(), Match(), other, other));
        Assert.All(speakers, s => Assert.Equal(role, s.RoleId));
        using var root = new TemporaryWorkbenchDirectory();
        using var result = new SpeakerAnalysisResult(Guid.NewGuid(), 0, 11_000_000,
            Path.Combine(root.Path, "preview"), speakers, turns) { TimingMode = "koumori_joint" };
        var preview = SpeakerAnalysisPreview.Create(result, new(new(0), new(11)),
            new Dictionary<Guid, ProjectSpeaker> { [role] = new() { Id = role, Name = "A" } });
        Assert.Single(preview.Turns.Select(t => t.IdentityId).Distinct());
        Assert.Equal(2, preview.Turns.Select(t => t.GroupId).Distinct().Count());
        Assert.Equal(preview.Turns[0].GroupId, preview.Turns[1].GroupId);
    }

    [Fact]
    public void HoleCanFollowAnAdjacentAnonymousPieceButNotConfirmAName()
    {
        var plan = Plan([1, 1, 0, 0, 1, 1]);
        var sample = new SpeakerCamObservation([1, 0], []);
        var result = Resolve(plan, Identities(plan, sample, sample, sample));
        var gap = Assert.Single(result.Turns, t => t.TimingReason == "nemotron_gap");
        Assert.Equal("speaker_fragment", gap.ReviewReason);
        Assert.Equal(0, result.Speakers[gap.Index].IdentityIndex);
        Assert.Null(result.Speakers[gap.Index].RoleId);
        var named = Resolve(plan, Identities(plan, Match(), Match(), sample));
        Assert.Equal(role, named.Speakers[gap.Index].SuggestedSpeakerId);
        Assert.Null(named.Speakers[gap.Index].RoleId);
        var conflict = Resolve(plan, Identities(plan, Match(), Match(), sample with
        {
            Matches = [new(Guid.NewGuid(), "B", .84, .9, 2, 2)]
        }));
        Assert.Null(conflict.Speakers[gap.Index].IdentityIndex);
        Assert.NotEqual(role, conflict.Speakers[gap.Index].SuggestedSpeakerId);
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public void LongBreakRequiresIndependentEvidenceOnBothSides(bool changed, int expected)
    {
        var masks = Enumerable.Repeat(1, 32).Concat(Enumerable.Repeat(0, 100)).Concat(Enumerable.Repeat(1, 32)).ToArray();
        var plan = Plan(masks, Enumerable.Range(0, 16).Select(i =>
        {
            var start = (4 * i + (i >= 8 ? 100 : 0)) * RATE;
            return new KoumoriSegment(start, start + 4 * RATE, 1, 0);
        }).ToArray());
        var samples = Enumerable.Range(0, 16).Select(i =>
            new SpeakerCamObservation(changed && i >= 8 ? [.6f, .8f] : [1f, 0f], [])).ToArray();
        var ids = Identities(plan, samples);
        var result = Resolve(plan, ids);
        Assert.Equal(expected, result.Speakers.Select(s => s.IdentityIndex).Distinct().Count());
        new NemotronSpeakerPrior(plan, ids).Apply(1, result.Speakers, result.Turns, default);
        Assert.Equal(expected, result.Speakers.Select(s => s.IdentityIndex).Distinct().Count());
        Assert.All(result.Speakers, s => Assert.Null(s.RoleId));
    }

    [Fact]
    public void CountPriorKeepsTwoReviewCentersUnderOneAnonymousIdentity()
    {
        var cues = Enumerable.Range(0, 7).Select(i =>
            new KoumoriSegment(3 * i * RATE, (3 * i + 2) * RATE, 1, 0)).ToArray();
        var plan = Plan(Enumerable.Range(0, 7).SelectMany(i => new[] { i < 6 ? 1 : 3, i < 6 ? 1 : 3, 0 })
            .ToArray(), cues);
        // Each mode has three mutually similar samples. Cross-mode pairs
        // score below the seed cutoff, but their centroids have cosine .60.
        var data = Enumerable.Range(0, 6).Select(i =>
        {
            float[] v = i < 3 ? [.83f, 0, 0, 0, 0, 0] : [.498f, .664f, 0, 0, 0, 0];
            var d = i < 3 ? 2 : 4;
            v[d] = .558f * (float)Math.Cos(i * Math.Tau / 3);
            v[d + 1] = .558f * (float)Math.Sin(i * Math.Tau / 3);
            SpeakerAcousticProfile.Normalize(v);
            return new SpeakerCamObservation(v, []);
        }).ToArray();
        var ids = Identities(plan, data);
        var (speakers, turns) = Resolve(plan, ids);
        Assert.Equal(2, speakers[..6].Select(s => s.IdentityIndex).Distinct().Count());
        var original = turns.ToArray();
        new NemotronSpeakerPrior(plan, ids).Apply(1, speakers, turns, default);
        Assert.Single(speakers[..6].Select(s => s.IdentityIndex).Distinct());
        Assert.Equal(2, speakers[..6].Select(s => s.CenterIndex).Distinct().Count());
        Assert.Null(speakers[6].IdentityIndex);
        Assert.All(speakers, s => Assert.Null(s.RoleId));
        Assert.Equal(original, turns);
        using var root = new TemporaryWorkbenchDirectory();
        using var result = new SpeakerAnalysisResult(Guid.NewGuid(), 0, 21_000_000,
            Path.Combine(root.Path, "preview"), speakers, turns) { TimingMode = "koumori_joint" };
        var preview = SpeakerAnalysisPreview.Create(result, new(new(0), new(21)), new Dictionary<Guid, ProjectSpeaker>());
        Assert.Single(preview.Turns.Take(6).Select(t => t.IdentityId).Distinct());
        Assert.Equal(2, preview.Turns.Take(6).Select(t => t.GroupId).Distinct().Count());
        Assert.All(preview.Turns, t => Assert.False(t.CanApply));
        var library = new SpeakerVoiceIndex([], SpeakerRecognitionPolicy.CamPlus);
        var batch = NemotronMixturePlan.Create(plan, ids, library, speakers, turns, default, useAnonymousModes: true);
        Assert.Equal(2, batch.Voices.Length);
        Assert.Single(Assert.Single(batch.Windows).References);
    }

    [Fact]
    public void PriorCannotMergeSimultaneousSpeakersOrForceAnUnrelatedGuest()
    {
        var plan = Plan([1, 1, 1, 3, 2, 2, 2, 0, 1, 1, 1],
            [new(0, 3 * RATE, 1, 0), new(4 * RATE, 7 * RATE, 1, 0), new(8 * RATE, 11 * RATE, 1, 0)]);
        var ids = Identities(plan, new([1, 0], []), new([1, 0], []), new([0, 1], []));
        var (speakers, turns) = Resolve(plan, ids);
        new NemotronSpeakerPrior(plan, ids).Apply(1, speakers, turns, default);
        Assert.Equal(3, speakers.Select(s => s.IdentityIndex).OfType<int>().Distinct().Count());
    }

    [Fact]
    public void ExtraUnverifiedClusterCannotRecruitAnotherUnassignedTurn()
    {
        var plan = Plan([1, 1, 0, 1, 1, 0, 1, 1, 0, 2, 2, 0, 2, 2, 0, 2, 2],
            Enumerable.Range(0, 6).Select(i => new KoumoriSegment(i * 3 * RATE, (i * 3 + 2) * RATE, 1, 0)).ToArray());
        var a = new SpeakerCamObservation([1, 0], []);
        var b = new SpeakerCamObservation([0, 1], []);
        var ids = Identities(plan, a, a, a, b, b, b);
        var (speakers, turns) = Resolve(plan, ids);
        speakers[5] = speakers[5] with { IdentityIndex = null, CenterIndex = null, IdentitySource = "unassigned" };
        Assert.NotNull(speakers[3].IdentityIndex);
        new NemotronSpeakerPrior(plan, ids).Apply(1, speakers, turns, default);
        Assert.NotEqual(speakers[0].IdentityIndex, speakers[3].IdentityIndex);
        Assert.Null(speakers[5].IdentityIndex);
        Assert.False(speakers[5].IsAttached);
    }

    [Fact]
    public void CountPriorOnlySuggestsKnownNamesAndNeverEnforcesAnUnderestimate()
    {
        var plan = Plan([1, 1, 0, 1, 1, 0, 2, 2, 0, 2, 2, 0, 1, 1],
            Enumerable.Range(0, 5).Select(i => new KoumoriSegment(3 * i * RATE, (3 * i + 2) * RATE, 1, 0)).ToArray());
        var other = Match() with { Matches = [new(Guid.NewGuid(), "B", .87, .87, 2, 2)], Vector = [0, 1] };
        var ids = Identities(plan, Match(), Match(), other, other, new([1, 0], []));
        var (speakers, turns) = Resolve(plan, ids);
        speakers[4] = speakers[4] with
        {
            IdentityIndex = null, RoleId = null, SuggestedSpeakerId = null, IdentitySource = "unassigned"
        };
        turns[4] = turns[4] with { ReviewReason = "speaker_identity_uncertain", SuggestedSpeakerId = null };
        var prior = new NemotronSpeakerPrior(plan, ids);
        prior.Apply(0, speakers, turns, default);
        Assert.Null(turns[4].SuggestedSpeakerId);
        prior.Apply(1, speakers, turns, default);
        Assert.NotEqual(speakers[0].IdentityIndex, speakers[2].IdentityIndex);
        Assert.Equal(role, turns[4].SuggestedSpeakerId);
        Assert.Null(speakers[4].RoleId);
        Assert.Equal("speaker_identity_uncertain", turns[4].ReviewReason);
        Assert.Throws<OperationCanceledException>(() => prior.Apply(1, speakers, turns, new CancellationToken(true)));
    }

    [Fact]
    public void RoleVotesDetectTwoStablePopulationsAndDoNotCountWeakRivals()
    {
        var other = Guid.NewGuid();
        var library = new SpeakerVoiceIndex(
            [new(new(role, "A", ""), [1, 0]), new(new(other, "B", ""), [0, 1])],
            SpeakerRecognitionPolicy.CamPlus, multiCenter: true);
        var plan = Plan(Enumerable.Repeat(1, 24).ToArray());
        var samples = Enumerable.Range(0, 6).Select(i =>
            new SpeakerCamObservation(i < 3 ? [1f, 0f] : [0f, 1f], [])).ToArray();
        var ids = new NemotronIdentities(plan, samples, library, default);
        var windows = plan.Parts.ToArray();
        var votes = new NemotronRoleVotes(windows, ids, default);
        Assert.True(votes.Assess(windows).Mixed);
        Assert.Null(votes.Assess(windows).Role);
        Assert.Equal(role, votes.Assess(windows[..3]).Role);
        Assert.Equal(other, votes.Assess(windows[3..]).Role);
        Assert.Null(votes.Assess(windows[..2]).Role);
    }

    [Fact]
    public void TwoModesOfOneSpeakerTakeOnlyOneMixtureSlot()
    {
        var cues = Enumerable.Range(0, 5).Select(i =>
            new KoumoriSegment(3 * i * RATE, (3 * i + 2) * RATE, 1, 0)).ToArray();
        var plan = Plan([1, 1, 0, 1, 1, 0, 1, 1, 0, 1, 1, 0, 3, 3], cues);
        var other = Match() with { Vector = [0f, 1f] };
        var ids = Identities(plan, Match(), Match(), other, other);
        var (speakers, turns) = Resolve(plan, ids);
        var library = new SpeakerVoiceIndex([], SpeakerRecognitionPolicy.CamPlus);
        var mixture = NemotronMixturePlan.Create(plan, ids, library, speakers, turns, default);
        Assert.Equal(2, mixture.Voices.Length);
        Assert.All(mixture.Voices, v => Assert.Equal(role, v.Role));
        var window = Assert.Single(mixture.Windows);
        var voice = mixture.Voices[Assert.Single(window.References)];
        Assert.Equal(speakers[3].CenterIndex, voice.Mode);
        Assert.Null(window.Target);
    }

    [Fact]
    public async Task SameTrackSplitRequiresPeakAndIndependentLocalCheck()
    {
        var plan = Plan([1, 1, 1, 1, 1, 1, 1, 1], peaks: [new(4 * RATE, KoumoriBoundaryKind.Start, .9f, 0)]);
        var a = new SpeakerCamObservation([1, 0], []);
        var b = new SpeakerCamObservation([0, 1], []);
        var identities = Identities(plan, a, b);
        var before = Resolve(plan, identities);
        Assert.Equal("speaker_identity_conflict", Assert.Single(before.Turns).ReviewReason);
        await plan.VerifyChangesAsync(identities, windows =>
        {
            Assert.Equal(2, windows.Length);
            Assert.Equal(4 * RATE, windows[0].EndSample);
            return Task.FromResult<IReadOnlyList<SpeakerCamObservation>>([a, b]);
        }, default);
        var after = Resolve(plan, identities);
        Assert.Equal(2, after.Turns.Length);
        Assert.NotEqual(after.Speakers[0].IdentityIndex, after.Speakers[1].IdentityIndex);
    }

    [Fact]
    public void FeaturesAtAChunkBoundaryMatchContinuousAudio()
    {
        using var root = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(root.Path, "speech.wav");
        SpeakerWaveFile.Write(path, Enumerable.Range(0, RATE).Select(i => .6f * MathF.Sin(i * .13f)).ToArray());
        var file = new SpeakerWaveFile(path);
        var frontend = new SpeakerNemotron.Frontend();
        var expected = new float[100 * SpeakerNemotron.BANDS];
        var actual = new float[expected.Length];
        frontend.Extract(file, 0, 100, expected);
        frontend.Extract(file, 0, 54, actual);
        frontend.Extract(file, 54, 46, actual.AsSpan(54 * SpeakerNemotron.BANDS));
        Assert.Equal(expected, actual);
        Assert.All(actual, value => Assert.True(float.IsFinite(value)));
    }

    [Theory]
    [InlineData(2, 110, true, true, false)]
    [InlineData(2, 110, true, true, true)]
    [InlineData(2, 110, true, true, false, true)]
    [InlineData(2, 0, true, false, false)]
    [InlineData(2, 110, false, false, false)]
    [InlineData(3, 110, true, false, false)]
    [InlineData(0, 110, true, false, false)]
    public void OnlyFinalReviewCanRetireADeferredGroupWithIndependentSceneVotes(
        int expected, int silence, bool twoPeople, bool split, bool registered, bool overlap = false)
    {
        var start = Enumerable.Range(0, 23).Select(i => 3 * i + (i >= 12 ? silence : 0)).ToArray();
        var masks = new int[start[^1] + 2];
        foreach (var at in start)
        {
            masks[at] = masks[at + 1] = 1;
        }
        var plan = Plan(masks, start.Select(at => new KoumoriSegment(at * RATE, (at + 2) * RATE, 1, 0)).ToArray());
        var data = start.Select((_, i) => Match(.62) with
        {
            Vector = i < 8 ? [1f, 0f, 0f] : i is >= 12 and < 20 ? [0f, 1f, 0f] :
                !twoPeople ? [.5f, 0f, MathF.Sqrt(.75f)] : i >= 20 ? [0f, .6f, .8f] : [.6f, 0f, .8f]
        }).ToArray();
        var ids = Identities(plan, data);
        var (speakers, turns) = Resolve(plan, ids);
        Assert.Equal(start.Length, speakers.Length);
        for (var i = 0; i < speakers.Length; i++)
        {
            int? id = i < 8 ? 0 : i is >= 12 and < 20 ? 12 : i == 11 ? null : 8;
            speakers[i] = speakers[i] with
            {
                IdentityIndex = id, CenterIndex = id, IdentitySource = id.HasValue ? "anonymous" : "unassigned",
                RoleId = registered && id == 0 ? role : null, IsAttached = false, SuggestedSpeakerId = null
            };
            turns[i] = turns[i] with
            {
                ReviewReason = speakers[i].RoleId.HasValue ? null : "speaker_identity_uncertain",
                SuggestedSpeakerId = null
            };
        }
        var prior = new NemotronSpeakerPrior(plan, ids);
        prior.Apply(expected, speakers, turns, default);
        Assert.Equal(8, speakers[8].IdentityIndex);
        int? initial = expected == 3 ? 8 : null;
        Assert.Equal(initial, speakers[11].IdentityIndex);
        if (overlap)
        {
            turns[11] = turns[11] with
            {
                IsOverlap = true, ReviewReason = "speaker_overlap",
                OverlapEvidence = [new(0, 16000, 1, 1, true, [new(null, 8, .8, .8)])],
                IsolatedAudioPath = "excerpt.wav"
            };
        }
        var before = turns.ToArray();
        prior.ReviewFinal(speakers, turns, default);
        Assert.Equal(before.Select(t => (t.Start, t.End, t.ReviewReason)),
            turns.Select(t => (t.Start, t.End, t.ReviewReason)));
        Assert.Equal(split ? 0 : 8, speakers[8].IdentityIndex);
        Assert.Equal(split ? 12 : 8, speakers[20].IdentityIndex);
        Assert.Equal(split && !overlap ? 0 : initial, speakers[11].IdentityIndex);
        if (overlap)
        {
            Assert.Null(Assert.Single(Assert.Single(turns[11].OverlapEvidence).Candidates).Group);
            Assert.Equal("excerpt.wav", turns[11].IsolatedAudioPath);
        }
        Assert.All(speakers[8..], speaker => Assert.Null(speaker.RoleId));
        if (registered)
        {
            Assert.Equal(role, turns[11].SuggestedSpeakerId);
            Assert.Equal("suggestion", speakers[11].IdentitySource);
            using var root = new TemporaryWorkbenchDirectory();
            using var result = new SpeakerAnalysisResult(Guid.NewGuid(), 0, 180_000_000,
                Path.Combine(root.Path, "preview"), speakers, turns) { TimingMode = "koumori_joint" };
            var preview = SpeakerAnalysisPreview.Create(result, new(new(0), new(180)),
                new Dictionary<Guid, ProjectSpeaker>());
            Assert.Equal(role, preview.Turns[11].SpeakerId);
            Assert.Null(preview.Turns[11].RecognizedSpeakerId);
            Assert.False(preview.Turns[11].CanApply);
            Assert.True(preview.Turns[11].NeedsReview);
        }
    }

    [Fact]
    public void ConflictingEnrolmentsRetireTheGroupEvenWithoutAnEstimatedCount()
    {
        var other = Guid.NewGuid();
        var library = new SpeakerVoiceIndex(
            [new(new(role, "A", ""), [1, 0]), new(new(other, "B", ""), [0, 1])],
            SpeakerRecognitionPolicy.CamPlus, multiCenter: true);
        var plan = Plan(Enumerable.Range(0, 6).SelectMany(_ => new[] { 1, 1, 0 }).ToArray(),
            Enumerable.Range(0, 6).Select(i => new KoumoriSegment(3 * i * RATE, (3 * i + 2) * RATE, 1, 0)).ToArray());
        var observations = Enumerable.Range(0, 6).Select(i =>
            new SpeakerCamObservation(i < 3 ? [1f, 0f] : [0f, 1f], [])).ToArray();
        var ids = new NemotronIdentities(plan, observations, library, default);
        var (speakers, turns) = Resolve(plan, ids);
        for (var i = 0; i < speakers.Length; i++)
        {
            speakers[i] = speakers[i] with { IdentityIndex = 0, CenterIndex = 0 };
        }
        new NemotronSessionClusters(plan, ids).Apply(speakers, turns, default);
        Assert.All(speakers, s => Assert.True(s.IsMixedGroup));
        var prior = new NemotronSpeakerPrior(plan, ids);
        prior.Apply(0, speakers, turns, default);
        prior.ReviewFinal(speakers, turns, default);
        Assert.All(speakers, s =>
        {
            Assert.Null(s.IdentityIndex);
            Assert.Null(s.CenterIndex);
            Assert.Equal("unassigned", s.IdentitySource);
        });
        Assert.All(turns, t => Assert.Equal("speaker_identity_conflict", t.ReviewReason));
    }
}
