using AegiNext.Inference;

namespace AegiNext.Speech;

public sealed record SpeakerInferenceOutput(IReadOnlyList<AnalyzedSpeaker> Speakers, IReadOnlyList<SpeakerInferenceTurn> Turns,
    IReadOnlyList<int>? SentenceSpeakers = null)
{
    public float[]? ActivityLogits { get; init; }
    public Dictionary<string, float[]>? Computed { get; init; }
    public IReadOnlyList<SpeakerCamObservation>? Observations { get; init; }
    public NemotronScores[]? Scores { get; init; }
    public IReadOnlyList<SpeakerCamReference>? CamReferences { get; init; }
    public IReadOnlyList<StageExecution> Executions { get; init; } = [];
    public string? ComputeFallbackReason { get; init; }
}
