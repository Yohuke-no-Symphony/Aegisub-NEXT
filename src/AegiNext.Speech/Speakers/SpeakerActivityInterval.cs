namespace AegiNext.Speech;

public sealed record SpeakerActivityInterval(int Speaker, long StartSample, long EndSample, float Confidence);
