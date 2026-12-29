using AegiNext.Core.Timing;

namespace AegiNext.Speech;

public sealed record SpeakerAnalysisTurn(int Index, string SpeakerId, long StartSample, long EndSample, MediaTime Start,
    MediaTime End, bool IsOverlap, string? ReviewReason, string? IsolatedAudioPath, long StemStartSample = 0)
{
    public int VoiceProbe { get; init; } = -1;
    public IReadOnlyList<int> CandidateIndices { get; init; } = [];
    public long? StemEndSample { get; init; }
    public IReadOnlyList<NemotronEvidence> OverlapEvidence { get; init; } = [];
    public string TimingReason { get; init; } = "activity_only";
    public Guid? SuggestedSpeakerId { get; init; }
    public IReadOnlyList<SpeakerMatchCandidate> LocalCandidates { get; init; } = [];
    public long StartTimeUs => Start.ToTimestamp(new(1, 1_000_000), MediaTimeRounding.TO_EVEN).Value;
    public long EndTimeUs => End.ToTimestamp(new(1, 1_000_000), MediaTimeRounding.TO_EVEN).Value;
}
