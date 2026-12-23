namespace AegiNext.Speech;

public sealed class SpeakerEnrollment(SpeakerVoiceReference reference, float[] embedding, float[]? samples = null)
{
    private float[]? audio = samples;

    public SpeakerVoiceReference Reference { get; } = reference;
    public float[] Embedding { get; } = embedding;
    public bool CanUseVoxLock => Reference.CanUseVoxLock || audio?.Length >= SpeakerVoiceTraining.MINIMUM_REFERENCE_SAMPLES;
    public float[] Samples => audio ??= Reference.ReadAudio();
}
