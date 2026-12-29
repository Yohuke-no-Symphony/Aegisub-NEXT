namespace AegiNext.Speech;

public sealed record SpeakerInferenceTurn(int Speaker, long StartSample, long EndSample, bool IsOverlap,
    string? ReviewReason = null, string? StemFile = null)
{
    public Guid? SuggestedSpeakerId { get; init; }
    public bool PreserveReview { get; init; }
    public int? ExtractedReference { get; init; }
    public IReadOnlyList<SpeakerMatchCandidate> LocalCandidates { get; init; } = [];
}
