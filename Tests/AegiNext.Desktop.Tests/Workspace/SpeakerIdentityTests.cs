using AegiNext.Desktop.Speech;
using AegiNext.Desktop.Workspace;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class SpeakerIdentityTests
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    private static readonly SpeakerRecognitionPolicy policy = SpeakerRecognitionPolicy.ForModel("eres2net-base");

    [Fact]
    public void RankingOnlyVerifiesTwoFinalistsAndKeepsTargetScoreAndStableTies()
    {
        var ids = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).Order().ToArray();
        var library = new SpeakerVoiceIndex([Sample(ids[3], 0, 1), Sample(ids[2], 1, 0),
            Sample(ids[1], 1, 0), Sample(ids[0], 1, 0)], policy);
        var ranked = library.Rank([1, 0], out var evidence);
        Assert.Equal(ids.Take(2), ranked.Select(candidate => candidate.RoleId));
        Assert.Equal(ids.Take(2), evidence.Select(sample => sample.RoleId));
        Assert.Equal(0d, library.Search.Score([1, 0], ids[3]));
        Assert.Empty(library.Search.TopTwo(null));
    }

    [Fact]
    public void ModelOnlyRoleSuppliesIdenticalScoresAndCannotProvideVoxLockAudio()
    {
        var id = Guid.NewGuid();
        var version = Guid.NewGuid();
        var live = new SpeakerVoiceIndex([Sample(id, 0.6f, 0.8f), Sample(id, 0.6f, -0.8f)], policy);
        var frozen = new SpeakerVoiceIndex([], policy, [new(id, "Role", version, [1, 0],
            [[0.6f, 0.8f], [0.6f, -0.8f]], ["a", "b"], [])]);
        var first = live.Rank([1, 0], out var original).Single();
        var second = frozen.Rank([1, 0], out var snapshot).Single();
        Assert.Equal(first.Score, second.Score);
        Assert.Equal(first.BestSampleScore, second.BestSampleScore);
        Assert.Equal(first.SupportingSamples, second.SupportingSamples);
        Assert.Equal(original.Select(item => (item.Score, item.PeerScore)), snapshot.Select(item => (item.Score, item.PeerScore)));
        Assert.All(snapshot, item =>
        {
            Assert.Equal(version, item.ModelVersionId);
            Assert.False(item.HasOriginalAudio);
        });
        Assert.Null(frozen.Reference(id));
    }

    [Fact]
    public void NormalizedMeanRecoversComplementarySamplesAndRetainsIndividualEvidence()
    {
        var role = Guid.NewGuid();
        var library = new SpeakerVoiceIndex([Sample(role, 0.6f, 0.8f), Sample(role, 0.6f, -0.8f)], policy);
        var candidate = Assert.Single(library.Rank([1, 0]));
        Assert.Equal(role, candidate.RoleId);
        Assert.Equal(1, candidate.Score, 5);
        Assert.Equal(0.6, candidate.BestSampleScore, 5);
        Assert.Equal(2, candidate.SupportingSamples);
        Assert.Equal(2, candidate.SampleCount);
    }

    [Fact]
    public void ReferenceEvidenceComparesSamplesAgainstOtherRecordingsWithoutSelfBias()
    {
        var role = Guid.NewGuid();
        var other = Guid.NewGuid();
        var library = new SpeakerVoiceIndex([Sample(role, 1, 0), Sample(role, 0, 1), Sample(other, -1, 0)], policy);
        var group = Assert.Single(SpeakerIdentityResolver.Resolve([Profile(0, 1, 0)], [], library));
        var samples = group.SampleEvidence.Where(item => item.RoleId == role).ToArray();
        Assert.Equal(2, samples.Length);
        Assert.Equal(1, samples[0].Score, 6);
        Assert.Equal(0, samples[1].Score, 6);
        Assert.All(samples, sample => Assert.Equal(0d, sample.PeerScore));
        Assert.Null(Assert.Single(group.SampleEvidence, item => item.RoleId == other).PeerScore);
    }

    [Fact]
    public void NormalizationDoesNotBiasTheMeanTowardEarlierClips()
    {
        var profile = new SpeakerAcousticProfile(0);
        profile.Observe([1, 0], RATE);
        profile.Observe([0, 1], RATE);
        profile.Observe([-1, 0], RATE);
        Assert.Equal(1, SpeakerAcousticProfile.Similarity(profile.Embedding, [0, 1]), 6);
        Assert.Equal(3 * RATE, profile.EvidenceSamples);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(400, true)]
    [InlineData(1600, false)]
    public void SimilarGroupsKeepTheirOwnEvidenceAndCannotCancelEachOther(int overlapMs, bool compatible)
    {
        var role = Guid.NewGuid();
        var index = new SpeakerVoiceIndex([Sample(role, 1, 0)], policy);
        var overlap = overlapMs * RATE / 1000;
        var turns = SpeakerActivityMap.Split([new(0, 0, 6 * RATE, 1), new(1, 6 * RATE - overlap, 13 * RATE, 1)]);
        var speakers = SpeakerIdentityResolver.Resolve([Profile(0, 1, 0), Profile(1, 0.96f, 0.28f)], turns, index);
        Assert.Equal(role, speakers[0].RoleId);
        Assert.NotEqual(speakers[0].SpeakerId, speakers[1].SpeakerId);
        Assert.Equal(compatible, speakers[1].RoleId == role);
        Assert.Equal(compatible, speakers[0].IdentityIndex == speakers[1].IdentityIndex);
        if (!compatible)
        {
            Assert.Equal(role, speakers[1].SuggestedSpeakerId);
        }
    }

    [Fact]
    public void AnonymousGroupingIsGlobalAndDoesNotBridgeAConcurrentPair()
    {
        var groups = new[] { Profile(0, 1, 0), Profile(1, 0.96f, 0.28f), Profile(2, 1, 0) };
        var turns = SpeakerActivityMap.Split([new(0, 0, 5 * RATE, 1), new(1, RATE, 6 * RATE, 1), new(2, 185 * RATE, 195 * RATE, 1)]);
        var speakers = SpeakerIdentityResolver.Resolve(groups, turns, new([], policy));
        Assert.Equal(speakers[0].IdentityIndex, speakers[2].IdentityIndex);
        Assert.NotEqual(speakers[0].IdentityIndex, speakers[1].IdentityIndex);
        Assert.All(speakers, speaker => Assert.Null(speaker.RoleId));
    }

    [Fact]
    public void WeakOrContestedMatchesSuggestWithoutBinding()
    {
        var role = Guid.NewGuid();
        var library = new SpeakerVoiceIndex([Sample(role, 1, 0), Sample(Guid.NewGuid(), 0.96f, 0.28f)], policy);
        var group = Assert.Single(SpeakerIdentityResolver.Resolve([Profile(0, 1, 0)], [], library));
        Assert.Null(group.RoleId);
        Assert.Equal(role, group.SuggestedSpeakerId);
        Assert.Equal(2, group.Candidates.Count);
        Assert.Null(Assert.Single(SpeakerIdentityResolver.Resolve([new(0)], [], library)).SuggestedSpeakerId);
    }

    [Fact]
    public void CampPlusRejectsLowMarginOfSafetyOnAnUnseenVoice()
    {
        var index = new SpeakerVoiceIndex([Sample(Guid.NewGuid(), 1, 0)], SpeakerRecognitionPolicy.ForModel("campplus-zh-en"));
        var result = Assert.Single(SpeakerIdentityResolver.Resolve([Profile(0, 0.657f, 0.754f)], [], index));
        Assert.Null(result.RoleId);
        Assert.NotNull(result.SuggestedSpeakerId);
    }

    [Fact]
    public void ConflictingSoloObservationPreventsAutomaticGroupConfirmation()
    {
        var role = Guid.NewGuid();
        var other = Guid.NewGuid();
        var index = new SpeakerVoiceIndex([Sample(role, 1, 0), Sample(other, 0, 1)], policy);
        var profile = Profile(0, 1, 0);
        profile.Observe([0, 1], 2 * RATE);
        var result = Assert.Single(SpeakerIdentityResolver.Resolve([profile], [], index));
        Assert.Null(result.RoleId);
        Assert.Equal(role, result.SuggestedSpeakerId);
        Assert.Equal(2, result.Candidates[0].SupportingClips);
        Assert.Equal(1, result.Candidates[1].SupportingClips);
    }

    [Fact]
    public void ConfirmingTheIsolatedCandidatePreservesAuditionOnlyForThatRole()
    {
        var role = Guid.NewGuid();
        var turn = new SpeakerTurnPreview(Guid.NewGuid(), Guid.NewGuid(), new(1), new(3), "", true, "overlap_review", true, 0)
        {
            SuggestedSpeakerId = role
        };
        Assert.True(turn.Assign(role, true).HasTargetAudio);
        Assert.False(turn.Assign(turn.SpeakerId, false).HasTargetAudio);
    }

    [Fact]
    public void SameStemWithDifferentGainIsNotTwoIndependentVoices()
    {
        Assert.True(SpeakerStemVerifier.AreDuplicates([0.1f, 0.2f, -0.3f], [-0.2f, -0.4f, 0.6f]));
        Assert.False(SpeakerStemVerifier.AreDuplicates([0.2f, 0, -0.2f], [0, 0.2f, 0]));
    }

    [Fact]
    public void TwoIndependentReferencesRecoverAWeakVoiceWithoutChainingTheResult()
    {
        var role = Guid.NewGuid();
        var library = new SpeakerVoiceIndex([Sample(role, 1, 0)], policy);
        var anchor = Profile(0, 0.8f, 0.6f);
        var recovered = Profile(1, 0.28f, 0.96f);
        var distant = Profile(2, -0.28f, 0.96f);
        var speakers = SpeakerIdentityResolver.Resolve([anchor, recovered, distant], [], library);
        Assert.Equal(role, speakers[1].RoleId);
        Assert.Equal(speakers[0].IdentityIndex, speakers[1].IdentityIndex);
        Assert.Equal("video", speakers[1].IdentitySource);
        Assert.Equal(2, Assert.Single(speakers[1].VideoEvidence).SupportingClips);
        Assert.Null(speakers[2].RoleId);
    }

    [Fact]
    public void OneLongRecordingOrSimultaneousSpeechCannotPromoteAWeakGroup()
    {
        var role = Guid.NewGuid();
        var library = new SpeakerVoiceIndex([Sample(role, 1, 0)], policy);
        var anchor = new SpeakerAcousticProfile(0);
        anchor.Observe([0.8f, 0.6f], 4 * RATE);
        var weak = Profile(1, 0.6f, 0.8f);
        var speakers = SpeakerIdentityResolver.Resolve([anchor, weak], [], library);
        Assert.Null(speakers[1].RoleId);
        Assert.Equal(role, speakers[1].SuggestedSpeakerId);
        var overlap = SpeakerActivityMap.Split([new(0, 0, 5 * RATE, 1), new(1, 3 * RATE, 8 * RATE, 1)]);
        speakers = SpeakerIdentityResolver.Resolve([Profile(0, 0.8f, 0.6f), weak], overlap, library);
        Assert.Null(speakers[1].RoleId);
        Assert.NotEqual(speakers[0].IdentityIndex, speakers[1].IdentityIndex);
    }

    [Fact]
    public void SimilarVideoReferencesForTwoRolesStayProvisional()
    {
        var library = new SpeakerVoiceIndex([Sample(Guid.NewGuid(), 1, 0), Sample(Guid.NewGuid(), 0, 1)], policy);
        var speakers = SpeakerIdentityResolver.Resolve([Profile(0, 1, 0), Profile(1, 0, 1), Profile(2, 0.71f, 0.704f)], [], library);
        Assert.Null(speakers[2].RoleId);
        Assert.Equal(2, speakers[2].VideoEvidence.Count);
    }

    [Fact]
    public void AWholeSentenceCannotUseItsOwnAudioAsIndependentEvidence()
    {
        var role = Guid.NewGuid();
        var library = new SpeakerVoiceIndex([Sample(role, 1, 0)], policy);
        var group = new SpeakerAcousticProfile(0);
        group.Observe([0.8f, 0.6f], 2 * RATE, 0);
        group.Observe([0.8f, 0.6f], 2 * RATE, 3 * RATE);
        var sentence = new SpeakerAcousticProfile(1) { IsSentence = true };
        sentence.Observe([0.6f, 0.8f], 2 * RATE, 3 * RATE);
        Assert.Null(SpeakerIdentityResolver.Resolve([group, sentence], [], library)[1].RoleId);
        Assert.Equal(role, SpeakerIdentityResolver.Resolve([group, Profile(1, 0.6f, 0.8f)], [], library)[1].RoleId);
    }

    [Fact]
    public void CentroidsNeverCountAsIndependentClips()
    {
        var role = Guid.NewGuid();
        var library = new SpeakerVoiceIndex([Sample(role, 1, 0)], policy);
        var a = new SpeakerAcousticProfile(0);
        var b = new SpeakerAcousticProfile(1);
        foreach (var group in new[] { a, b })
        {
            group.Observe([0.6f, 0.8f], 2 * RATE);
            group.Observe([0.6f, -0.8f], 2 * RATE);
        }
        var weak = new SpeakerAcousticProfile(2) { IsSentence = true };
        weak.Observe([1, 0], RATE);
        var result = SpeakerIdentityResolver.Resolve([a, b, weak], [], library)[2];
        Assert.Null(result.RoleId);
        Assert.Equal(2, result.VideoEvidence.Count);
        Assert.All(result.VideoEvidence, match => Assert.Equal(0, match.SupportingClips));
    }

    [Fact]
    public void MissingDiarizationRetainsOneIdentityPerVoice()
    {
        var role = Guid.NewGuid();
        var library = new SpeakerVoiceIndex([Sample(role, 1, 0)], policy);
        var groups = Enumerable.Range(0, 4).Select(index =>
        {
            var profile = new SpeakerAcousticProfile(index) { IsSentence = true };
            profile.Observe(index < 2 ? [1, 0] : [0, 1], 4 * RATE, index * 6 * RATE);
            return profile;
        }).ToArray();
        var result = SpeakerIdentityResolver.Resolve(groups, [], library);
        Assert.Equal(role, result[0].RoleId);
        Assert.Equal(result[0].IdentityIndex, result[1].IdentityIndex);
        Assert.Null(result[2].RoleId);
        Assert.Equal(result[2].IdentityIndex, result[3].IdentityIndex);
        Assert.NotEqual(result[0].IdentityIndex, result[2].IdentityIndex);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LocalCorroborationRequiresIndependentReferencesAndNoInterveningOverlap(bool overlap)
    {
        var role = Guid.NewGuid();
        var library = new SpeakerVoiceIndex([Sample(role, 1, 0)], policy);
        var anchor = Profile(0, 0.8f, 0.6f);
        var first = new SpeakerAcousticProfile(1) { IsSentence = true };
        var next = new SpeakerAcousticProfile(2) { IsSentence = true };
        first.Observe([0, 1], 2 * RATE, 0);
        next.Observe([0.6f, 0.8f], 2 * RATE, 2 * RATE);
        SpeakerInferenceTurn[] turns = overlap ? [new(0, RATE, 3 * RATE, true)] : [];
        var result = SpeakerIdentityResolver.Resolve([anchor, first, next], turns, library);
        Assert.Equal(overlap ? null : role, result[1].RoleId);
        if (!overlap)
        {
            Assert.Equal("video_context", result[1].IdentitySource);
            Assert.Equal(2, Assert.Single(result[1].VideoEvidence).SupportingClips);
        }
    }

    [Fact]
    public void AdjacentSoloPhrasesMustRespectOtherOverlapsBetweenTheirOriginalGroups()
    {
        var role = Guid.NewGuid();
        var library = new SpeakerVoiceIndex([Sample(role, 1, 0)], policy);
        var anchor = Profile(0, 0.8f, 0.6f);
        var weak = Profile(1, 0.28f, 0.96f);
        var first = new SpeakerAcousticProfile(2) { IsSentence = true };
        var next = new SpeakerAcousticProfile(3) { IsSentence = true };
        first.Observe([0, 1], 2 * RATE, 0);
        next.Observe([0.6f, 0.8f], 2 * RATE, 2 * RATE);
        SpeakerInferenceTurn[] turns =
        [
            new(0, 0, 2 * RATE, false), new(1, 2 * RATE, 4 * RATE, false),
            new(0, 10 * RATE, 12 * RATE, true), new(1, 10 * RATE, 12 * RATE, true)
        ];
        var result = SpeakerIdentityResolver.Resolve([anchor, weak, first, next], turns, library);
        Assert.Null(result[1].RoleId);
        Assert.Null(result[2].RoleId);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void IndependentGroupsCanCorroborateTheSameLibraryRoleWithoutBecomingNewReferences(
        bool simultaneous, bool complementary, bool confirmed)
    {
        var role = Guid.NewGuid();
        var library = new SpeakerVoiceIndex([new(new(role, "role", "unused"), [1, 0, 0], [])], policy);
        var first = new SpeakerAcousticProfile(0);
        var second = new SpeakerAcousticProfile(1);
        var weak = new SpeakerAcousticProfile(2);
        for (var i = 0; i < 2; i++)
        {
            first.Observe([0.64f, 0.68f, 0.35777f], 2 * RATE);
            second.Observe([0.64f, 0.68f, complementary ? -0.35777f : 0.35777f], 2 * RATE);
            weak.Observe([0, 1, 0], 2 * RATE);
        }
        SpeakerInferenceTurn[] turns = simultaneous ? [new(0, 0, RATE, true), new(1, 0, RATE, true)] : [];
        var result = SpeakerIdentityResolver.Resolve([first, second, weak], turns, library);
        Assert.Equal(confirmed, result[0].RoleId == role);
        Assert.Equal(confirmed, result[1].RoleId == role);
        Assert.Null(result[2].RoleId);
        if (confirmed)
        {
            Assert.Equal(result[0].IdentityIndex, result[1].IdentityIndex);
            Assert.Equal("video_consensus", result[0].IdentitySource);
            Assert.True(Assert.Single(result[1].VideoEvidence).CombinedLibraryScore >= policy.Recognition);
        }
    }

    private static SpeakerEnrollment Sample(Guid role, float x, float y) => new(new(role, "role", "unused"), [x, y], []);

    private static SpeakerAcousticProfile Profile(int id, float x, float y)
    {
        var profile = new SpeakerAcousticProfile(id);
        profile.Observe([x, y], 2 * RATE);
        profile.Observe([x, y], 2 * RATE);
        return profile;
    }
}
