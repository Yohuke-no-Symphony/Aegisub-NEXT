using AegiNext.Inference;

namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerInferenceOutput(IReadOnlyList<AnalyzedSpeaker> Speakers, IReadOnlyList<SpeakerInferenceTurn> Turns,
    IReadOnlyList<int>? SentenceSpeakers = null)
{
    public Dictionary<string, float[]>? Computed { get; init; }
    public IReadOnlyList<StageExecution> Executions { get; init; } = [];
    public string? ComputeFallbackReason { get; init; }
}
