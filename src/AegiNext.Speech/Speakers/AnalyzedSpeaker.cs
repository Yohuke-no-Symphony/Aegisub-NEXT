namespace AegiNext.Speech;

public sealed record AnalyzedSpeaker(string SpeakerId, Guid? RoleId, string DisplayName, double? MatchScore)
{
    public string IdentitySource { get; init; } = "anonymous";
    public IReadOnlyList<SpeakerVideoEvidence> VideoEvidence { get; init; } = [];
    public int? IdentityIndex { get; init; }
    // A review group is an acoustic mode, independent of the person's identity.
    public int? CenterIndex { get; init; }
    public bool IsMixedGroup { get; init; }
    public bool IsAttached { get; init; }
    public Guid? SuggestedSpeakerId { get; init; }
    public IReadOnlyList<SpeakerMatchCandidate> Candidates { get; init; } = [];
    public IReadOnlyList<SpeakerSampleEvidence> SampleEvidence { get; init; } = [];
    public long EvidenceSamples { get; init; }
    public int EvidenceCount { get; init; }
}
