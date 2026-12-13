namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerAlignedSpan(long Start, long End, SpeakerInferenceTurn? Source, string Reason,
    IReadOnlyList<int> CandidateIndices)
{
    internal long Duration => End - Start;
}
