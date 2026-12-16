namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerInferenceOutput(IReadOnlyList<AnalyzedSpeaker> Speakers, IReadOnlyList<SpeakerInferenceTurn> Turns,
    IReadOnlyList<int>? SentenceSpeakers = null)
{
    public Dictionary<string, float[]>? Computed { get; init; }
}
