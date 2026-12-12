namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerEnrollment(SpeakerVoiceReference Reference, float[] Embedding, float[] Samples)
{
    internal bool CanUseVoxLock => Samples.Length >= SpeakerVoxLock.MINIMUM_REFERENCE_SAMPLES;
}
