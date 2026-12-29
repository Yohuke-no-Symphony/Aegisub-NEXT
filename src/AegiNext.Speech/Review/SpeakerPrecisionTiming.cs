using AegiNext.Inference;
using AegiNext.Koumori;

namespace AegiNext.Speech;

public sealed record SpeakerPrecisionTiming(string Mode, string? FallbackReason, IReadOnlyList<KoumoriAnalysisRange>? Ranges)
{
    public Guid? TimingResultId { get; init; }
    public SpeakerFrameCoverage? Coverage { get; init; }
    public KoumoriAnalysisResult? Original { get; init; }
    public bool Reused { get; init; }
    public IReadOnlyList<int> CandidateIndices { get; init; } = [];
    public IReadOnlyList<StageExecution> Executions { get; init; } = [];

    public static SpeakerPrecisionTiming FromResult(KoumoriAnalysisResult result, KoumoriAnalysisRange requested,
        Guid resultId, bool reused, SpeakerFrameCoverage? coverage = null)
    {
        if (!SpeakerTimingRanges.Covers(result.Range, requested))
        {
            throw new ArgumentException("The timing result does not cover the requested audio.", nameof(result));
        }
        var indices = new List<int>();
        var candidates = SpeakerTimingRanges.Clip(result.Segments, requested, indices);
        return new("koumori", null, candidates)
        {
            Coverage = coverage, Original = result, TimingResultId = resultId, Reused = reused, CandidateIndices = indices, Executions = result.Executions
        };
    }
}
