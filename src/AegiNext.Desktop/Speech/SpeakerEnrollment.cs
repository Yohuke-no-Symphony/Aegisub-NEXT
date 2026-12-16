namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerEnrollment(SpeakerVoiceReference reference, float[] embedding, float[]? samples = null)
{
    private float[]? audio = samples;

    internal SpeakerVoiceReference Reference { get; } = reference;
    internal float[] Embedding { get; } = embedding;
    internal bool CanUseVoxLock => Reference.CanUseVoxLock || audio?.Length >= SpeakerVoxLock.MINIMUM_REFERENCE_SAMPLES;
    internal float[] Samples => audio ??= Reference.ReadAudio();
}
