namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerPrecisionWindow(SpeakerPrecisionRegion Region, long Start, long End,
    long ReadStart, long ReadEnd, long LimitStart, long LimitEnd);
