namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerActivityInterval(int Speaker, long StartSample, long EndSample, float Confidence);
