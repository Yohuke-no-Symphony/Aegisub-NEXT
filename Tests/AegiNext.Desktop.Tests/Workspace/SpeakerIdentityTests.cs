using AegiNext.Desktop.Speech;
using AegiNext.Desktop.Workspace;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class SpeakerIdentityTests
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    private static readonly SpeakerRecognitionPolicy policy = SpeakerRecognitionPolicy.ForModel("eres2net-base");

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

    private static SpeakerEnrollment Sample(Guid role, float x, float y) => new(new(role, "role", "unused"), [x, y], []);

    private static SpeakerAcousticProfile Profile(int id, float x, float y)
    {
        var profile = new SpeakerAcousticProfile(id);
        profile.Observe([x, y], 2 * RATE);
        profile.Observe([x, y], 2 * RATE);
        return profile;
    }
}
