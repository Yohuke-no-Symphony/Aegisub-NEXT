using AegiNext.Inference;

namespace AegiNext.Koumori;

/// <summary>
/// Immutable predictions for a requested media range; callers apply project time mapping.
/// </summary>
public sealed record KoumoriAnalysisResult(
    string ModelId,
    KoumoriAnalysisRange Range,
    IReadOnlyList<KoumoriSegment> Segments,
    IReadOnlyList<KoumoriBoundary> Boundaries)
{
    public IReadOnlyList<StageExecution> Executions { get; init; } = [];
    public KoumoriGeneration? Generation { get; init; }
    public IReadOnlyList<KoumoriBoundary> GenerationPeaks { get; init; } = [];
}
