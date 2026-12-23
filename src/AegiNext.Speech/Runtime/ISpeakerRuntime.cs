namespace AegiNext.Speech;

public interface ISpeakerRuntime
{
    float[]? Embed(float[] samples);
    IReadOnlyList<SpeakerActivityInterval> Segment(float[] samples, Action<int, int>? progress);
    IVoxLockRuntime? VoxLock { get; }
}
