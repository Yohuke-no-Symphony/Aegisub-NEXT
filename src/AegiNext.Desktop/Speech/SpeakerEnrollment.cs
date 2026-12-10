namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerEnrollment(SpeakerVoiceReference Reference, float[] Embedding, float[] Samples);
