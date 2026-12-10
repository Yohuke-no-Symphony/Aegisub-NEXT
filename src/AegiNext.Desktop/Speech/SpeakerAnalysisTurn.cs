namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerAnalysisTurn(int Index, string SpeakerId, long StartTimeUs, long EndTimeUs, string Text,
    bool IsOverlap, string? ReviewReason, string? IsolatedAudioPath);
