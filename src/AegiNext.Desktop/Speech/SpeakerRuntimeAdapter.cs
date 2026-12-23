using System.Runtime.ExceptionServices;
using SherpaOnnx;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerRuntimeAdapter(SpeakerAnalysisModels models, SpeakerExecution execution) : ISpeakerRuntime, IDisposable
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    private OfflineSpeakerDiarization? diarizer;
    private SpeakerVoiceEncoder? extractor;
    private SpeakerVoxLock? voxLock;

    public IVoxLockRuntime? VoxLock => models.VoxLockEnrollPath is { } enroll && models.VoxLockChunkPath is { } chunk
        ? voxLock ??= new(ModelPath(enroll, "enroll.onnx"), ModelPath(chunk, "chunk.onnx"), execution)
        : null;

    private string? embedding;
    private string Embedding => embedding ??= ModelPath(models.EmbeddingPath, "embedding.onnx");

    public float[]? Embed(float[] samples) => (extractor ??= new(Embedding, execution)).Embed(samples);

    public IReadOnlyList<SpeakerActivityInterval> Segment(float[] samples, Action<int, int>? progress)
    {
        diarizer ??= Create(ModelPath(models.SegmentationPath, "segmentation.onnx"), Embedding, execution);
        ExceptionDispatchInfo? progressError = null;
        var result = progress is null ? diarizer.Process(samples) : diarizer.ProcessWithCallback(samples, ReportChunk, IntPtr.Zero);
        execution.RecordNative(SpeakerExecution.SEGMENTATION);
        progressError?.Throw();
        return result.Select(segment => new SpeakerActivityInterval(segment.Speaker,
            (long)Math.Round(segment.Start * RATE), (long)Math.Round(segment.End * RATE), segment.Confidence)).ToArray();

        int ReportChunk(int completedChunks, int totalChunks, IntPtr _)
        {
            if (progressError is null)
            {
                try
                {
                    progress?.Invoke(completedChunks, totalChunks);
                }
                catch (Exception error)
                {
                    progressError = ExceptionDispatchInfo.Capture(error);
                }
            }
            return 0;
        }
    }

    private static OfflineSpeakerDiarization Create(string segmentation, string embedding, SpeakerExecution execution)
    {
        var config = new OfflineSpeakerDiarizationConfig();
        config.Segmentation.Pyannote.Model = segmentation;
        config.Segmentation.NumThreads = 2;
        config.Segmentation.Provider = execution.Configure(SpeakerExecution.SEGMENTATION);
        config.Embedding.Model = embedding;
        config.Embedding.NumThreads = 2;
        config.Embedding.Provider = "cpu";
        config.Clustering.ComputeConfidence = 1;
        return new(config);
    }

    public void Dispose()
    {
        voxLock?.Dispose();
        extractor?.Dispose();
        diarizer?.Dispose();
    }

    private static string ModelPath(string path, string alias)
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
