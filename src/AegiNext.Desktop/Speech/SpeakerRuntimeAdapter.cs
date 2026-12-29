using Microsoft.ML.OnnxRuntime;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerRuntimeAdapter(SpeakerAnalysisModels models, SpeakerExecution execution,
    bool limitGpuShapes) : ISpeakerRuntime, IDisposable
{
    private InferenceSession? diarizer;
    private SpeakerVoiceEncoder? extractor;
    private SpeakerVoxLock? voxLock;

    public IVoxLockRuntime? VoxLock => models.VoxLockEnrollPath is { } enroll && models.VoxLockChunkPath is { } chunk
        ? voxLock ??= new(ModelPath(enroll, "enroll.onnx"), ModelPath(chunk, "chunk.onnx"), execution)
        : null;

    private string? embedding;
    private string Embedding => embedding ??= ModelPath(models.EmbeddingPath, "embedding.onnx");

    private SpeakerVoiceEncoder Encoder => extractor ??= new(Embedding, execution, limitGpuShapes);

    public float[]? Embed(float[] samples) => Encoder.Embed(samples);
    public float[]? EmbedReference(float[] samples) => Encoder.EmbedReference(samples);
    public float[]? EmbedContext(float[] samples) => Encoder.EmbedContext(samples);
    public float[]?[] EmbedWindows(IReadOnlyList<float[]> windows) => Encoder.EmbedWindows(windows);

    public IReadOnlyList<SpeakerActivityInterval> Segment(float[] samples, Action<int, int>? progress)
    {
        diarizer ??= SpeakerNemotron.Open(models.SegmentationPath);
        var scores = SpeakerNemotron.AnalyzeBlock(diarizer, samples,
            (done, total) => progress?.Invoke(checked((int)done), checked((int)total)));
        execution.RecordNative(SpeakerExecution.SEGMENTATION);
        return NemotronActivity.Intervals(scores, 0, 0, samples.Length);
    }

    public void Dispose()
    {
        voxLock?.Dispose();
        extractor?.Dispose();
        diarizer?.Dispose();
    }

    internal static string ModelPath(string path, string alias)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("A speaker model file is missing.", path);
        }
        if (!OperatingSystem.IsWindows() || path.All(char.IsAscii))
        {
            return path;
        }
        File.Copy(path, alias);
        return alias;
    }
}
