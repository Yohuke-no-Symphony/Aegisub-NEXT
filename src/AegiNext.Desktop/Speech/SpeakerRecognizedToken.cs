namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerRecognizedToken(string Text, long? StartTimeUs, long? EndTimeUs, double? Probability);
