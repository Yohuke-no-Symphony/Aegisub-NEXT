namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerRecognizedSegment(long StartTimeUs, long EndTimeUs, string Text);
