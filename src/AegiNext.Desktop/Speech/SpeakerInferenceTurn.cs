namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerInferenceTurn(int Speaker, long StartSample, long EndSample, bool IsOverlap,
    string? ReviewReason = null, string? StemFile = null)
{
    internal bool RequiresTargetAudio => IsOverlap || ReviewReason == "target_voice_unverified";
}
