namespace AegiNext.Speech;

// Only compact, immutable results survive the scan. Window vectors are released after each turn.
internal sealed record SpeakerTurnEvidence(SpeakerInferenceTurn Turn, float[] Vector, bool ChangeRisk,
    float[]? Interior, IReadOnlyList<(long Start, long End)> WeakSpans)
{
    internal long Duration => Turn.EndSample - Turn.StartSample;
    internal bool CanSeed => !ChangeRisk && Duration is >= 24_000 and <= 128_000;
}
