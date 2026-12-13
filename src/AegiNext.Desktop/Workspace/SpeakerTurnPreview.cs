using AegiNext.Core.Timing;
using AegiNext.Desktop.Speech;

namespace AegiNext.Desktop.Workspace;

internal sealed record SpeakerTurnPreview(Guid Id, Guid SpeakerId, MediaTime Start, MediaTime End, string Text,
    bool IsOverlap, string? ReviewReason, bool HasTargetAudio, int SourceIndex, double? VoiceMatchScore = null)
{
    internal Guid? GroupId { get; init; }
    internal Guid? IdentityId { get; init; }
    internal string IdentitySource { get; init; } = "unassigned";
    internal Guid? RecognizedSpeakerId { get; init; }
    internal IReadOnlyList<SpeakerVideoEvidence> VideoEvidence { get; init; } = [];
    internal IReadOnlyList<int> CandidateIndices { get; init; } = [];
    internal string TimingReason { get; init; } = "activity_only";
    internal Guid? SuggestedSpeakerId { get; init; }
    internal bool IsIndividuallyReviewed { get; init; }
    internal IReadOnlyList<SpeakerMatchCandidate> Candidates { get; init; } = [];
    internal IReadOnlyList<SpeakerMatchCandidate> LocalCandidates { get; init; } = [];
    internal IReadOnlyList<SpeakerSampleEvidence> SampleEvidence { get; init; } = [];
    internal long EvidenceSamples { get; init; }
    internal int EvidenceCount { get; init; }
    internal bool IsTooShort => End - Start < new MediaTime(SpeakerTimingAlignment.MINIMUM_SAMPLES, SpeakerWaveFile.SAMPLE_RATE);
    internal bool NeedsReview => ReviewReason is not null || SpeakerId == Guid.Empty || IsTooShort;
    internal bool CanApply => !NeedsReview;
    internal bool CanReviewTogether => !IsIndividuallyReviewed && ReviewReason is null or "speaker_identity_uncertain" &&
        End - Start >= new MediaTime(SpeakerTimingAlignment.SHORT_SAMPLES, SpeakerWaveFile.SAMPLE_RATE);

    internal bool CanAssignGroup(Guid role) => CanReviewTogether &&
        (!RecognizedSpeakerId.HasValue || RecognizedSpeakerId == role);

    internal SpeakerTurnPreview Assign(Guid role, bool individual) => this with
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
