using AegiNext.Core.Timing;

namespace AegiNext.Speech;

public sealed record SpeakerTurnPreview(Guid Id, Guid SpeakerId, MediaTime Start, MediaTime End, string Text,
    bool IsOverlap, string? ReviewReason, bool HasTargetAudio, int SourceIndex, double? VoiceMatchScore = null)
{
    public IReadOnlyList<NemotronEvidence> OverlapEvidence { get; init; } = [];
    public Guid? GroupId { get; init; }
    public Guid? IdentityId { get; init; }
    public string IdentitySource { get; init; } = "unassigned";
    public Guid? RecognizedSpeakerId { get; init; }
    public IReadOnlyList<SpeakerVideoEvidence> VideoEvidence { get; init; } = [];
    public IReadOnlyList<int> CandidateIndices { get; init; } = [];
    public string TimingReason { get; init; } = "activity_only";
    public Guid? SuggestedSpeakerId { get; init; }
    public bool IsIndividuallyReviewed { get; init; }
    public IReadOnlyList<SpeakerMatchCandidate> Candidates { get; init; } = [];
    public IReadOnlyList<SpeakerMatchCandidate> LocalCandidates { get; init; } = [];
    public IReadOnlyList<SpeakerSampleEvidence> SampleEvidence { get; init; } = [];
    public long EvidenceSamples { get; init; }
    public int EvidenceCount { get; init; }
    public bool TimingEdited { get; init; }
    public bool IsTooShort => End - Start < new MediaTime(SpeakerTimingAlignment.MINIMUM_SAMPLES, SpeakerWaveFile.SAMPLE_RATE);
    public bool NeedsReview => ReviewReason is not null || SpeakerId == Guid.Empty || IsTooShort;
    public bool CanApply => !NeedsReview;
    public bool CanReviewTogether => !IsIndividuallyReviewed && ReviewReason is null or "speaker_identity_uncertain" &&
        End - Start >= new MediaTime(SpeakerTimingAlignment.SHORT_SAMPLES, SpeakerWaveFile.SAMPLE_RATE);

    public bool CanAssignGroup(Guid role) => CanReviewTogether &&
        (!RecognizedSpeakerId.HasValue || RecognizedSpeakerId == role);

    public SpeakerTurnPreview Assign(Guid role, bool individual) => this with
    {
        SpeakerId = role,
        IdentitySource = individual ? "manual_turn" : "manual_group",
        ReviewReason = IsTooShort ? "speaker_fragment" : null,
        SuggestedSpeakerId = null,
        IsIndividuallyReviewed = individual,
        HasTargetAudio = (SuggestedSpeakerId ?? SpeakerId) == role && HasTargetAudio,
        VoiceMatchScore = SpeakerId == role ? VoiceMatchScore : Candidates.FirstOrDefault(value => value.RoleId == role)?.Score
    };
}
