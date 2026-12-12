namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerRecognizedSegment(long StartTimeUs, long EndTimeUs, string Text)
{
    internal IReadOnlyList<SpeakerRecognizedToken> Tokens { get; init; } = [];
}
