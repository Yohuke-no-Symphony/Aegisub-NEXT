using AegiNext.Core.Timing;
using AegiNext.Desktop.Speech;

namespace AegiNext.Desktop.Workspace;

internal sealed record SpeakerTurnPreview(Guid Id, Guid SpeakerId, MediaTime Start, MediaTime End, string Text,
    bool IsOverlap, string? ReviewReason, bool HasTargetAudio, int SourceIndex, double? VoiceMatchScore = null)
{
    internal Guid? GroupId { get; init; }
    internal Guid? SuggestedSpeakerId { get; init; }
    internal bool IsIndividuallyReviewed { get; init; }
    internal IReadOnlyList<SpeakerMatchCandidate> Candidates { get; init; } = [];
    internal IReadOnlyList<SpeakerMatchCandidate> LocalCandidates { get; init; } = [];
    internal IReadOnlyList<SpeakerSampleEvidence> SampleEvidence { get; init; } = [];
    internal long EvidenceSamples { get; init; }
    internal int EvidenceCount { get; init; }
    internal bool NeedsReview => ReviewReason is not null || SpeakerId == Guid.Empty;
    internal bool CanApply => !NeedsReview;

    internal SpeakerTurnPreview Assign(Guid role, bool individual) => this with
    {
        SpeakerId = role,
        ReviewReason = null,
        SuggestedSpeakerId = null,
        IsIndividuallyReviewed = individual,
        HasTargetAudio = (SuggestedSpeakerId ?? SpeakerId) == role && HasTargetAudio,
        VoiceMatchScore = SpeakerId == role ? VoiceMatchScore : Candidates.FirstOrDefault(value => value.RoleId == role)?.Score
    };
}
