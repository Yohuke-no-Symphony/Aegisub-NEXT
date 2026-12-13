namespace AegiNext.Desktop.Speech;

internal sealed record AnalyzedSpeaker(string SpeakerId, Guid? RoleId, string DisplayName, double? MatchScore)
{
    public int? IdentityIndex { get; init; }
    public Guid? SuggestedSpeakerId { get; init; }
    public IReadOnlyList<SpeakerMatchCandidate> Candidates { get; init; } = [];
    public IReadOnlyList<SpeakerSampleEvidence> SampleEvidence { get; init; } = [];
    public long EvidenceSamples { get; init; }
    public int EvidenceCount { get; init; }
}
