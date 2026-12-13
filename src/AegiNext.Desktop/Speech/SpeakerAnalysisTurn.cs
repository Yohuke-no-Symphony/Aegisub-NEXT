using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerAnalysisTurn(int Index, string SpeakerId, long StartSample, long EndSample, MediaTime Start,
    MediaTime End, bool IsOverlap, string? ReviewReason, string? IsolatedAudioPath, long StemStartSample = 0)
{
    internal IReadOnlyList<int> CandidateIndices { get; init; } = [];
    internal string TimingReason { get; init; } = "activity_only";
    internal Guid? SuggestedSpeakerId { get; init; }
    internal IReadOnlyList<SpeakerMatchCandidate> LocalCandidates { get; init; } = [];
    internal long StartTimeUs => Start.ToTimestamp(new(1, 1_000_000), MediaTimeRounding.TO_EVEN).Value;
    internal long EndTimeUs => End.ToTimestamp(new(1, 1_000_000), MediaTimeRounding.TO_EVEN).Value;
}
