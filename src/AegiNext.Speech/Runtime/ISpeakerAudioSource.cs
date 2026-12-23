namespace AegiNext.Speech;

/// <summary>Random access to 16 kHz mono audio with optional surrounding context for diarization.</summary>
public interface ISpeakerAudioSource
{
    long SampleCount { get; }
    float[] Read(long start, int count);
    (long Start, float[] Pcm) ReadDiarizationWindow(long coreStart, long coreEnd);
}
