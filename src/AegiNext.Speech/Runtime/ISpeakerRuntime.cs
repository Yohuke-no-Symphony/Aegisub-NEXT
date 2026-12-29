namespace AegiNext.Speech;

public interface ISpeakerRuntime
{
    float[]? Embed(float[] samples);
    float[]? EmbedReference(float[] samples) => Embed(samples);
    float[]? EmbedContext(float[] samples) => Embed(samples);
    float[]?[] EmbedWindows(IReadOnlyList<float[]> windows) => windows.Select(Embed).ToArray();
    IReadOnlyList<SpeakerActivityInterval> Segment(float[] samples, Action<int, int>? progress);
    IVoxLockRuntime? VoxLock { get; }
}
