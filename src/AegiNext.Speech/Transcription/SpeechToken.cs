namespace AegiNext.Speech;

public sealed record SpeechToken(string Text, long? StartTimeUs, long? EndTimeUs, double? Probability);
