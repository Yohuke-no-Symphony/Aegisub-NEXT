using AegiNext.Inference;
using Microsoft.ML.OnnxRuntime;
using SherpaOnnx;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerVoiceEncoder(string embedding, SpeakerExecution execution) : IDisposable
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    private readonly SpeakerEmbeddingExtractor extractor = new(new()
    {
        Model = embedding,
        NumThreads = 2,
        Provider = execution.Configure(SpeakerExecution.EMBEDDING)
    });
    private SpeakerOnnxEncoder? accelerated;

    internal float[]? Embed(float[] samples)
    {
        if (samples.Length < RATE / 2 || !HasSignal(samples))
        {
            return null;
        }
        if (execution.Backend is InferenceBackend.Gpu or InferenceBackend.Npu)
        {
            try
            {
                accelerated ??= new(embedding, execution.Backend);
                return accelerated.Embed(samples, EmbedNative, execution);
            }
            catch (Exception error) when (error is OnnxRuntimeException or TypeInitializationException or DllNotFoundException)
            {
                throw new InferenceBackendException($"Could not compute the speaker embedding on {execution.Backend}.", error);
            }
        }
        var vector = EmbedNative(samples);
        if (vector is not null)
        {
            execution.RecordNative(SpeakerExecution.EMBEDDING);
        }
        return vector;
    }

    private float[]? EmbedNative(float[] samples)
    {
        using var stream = extractor.CreateStream();
        stream.AcceptWaveform(RATE, samples);
        stream.InputFinished();
        if (!extractor.IsReady(stream))
        {
            return null;
        }
        var value = extractor.Compute(stream);
        return SpeakerAcousticProfile.Normalize(value) ? value : null;
    }

    internal static bool HasSignal(float[] samples) => samples.Length > 0 &&
        samples.Sum(sample => (double)sample * sample) / samples.Length > 1e-6;

    public void Dispose()
    {
        accelerated?.Dispose();
        extractor.Dispose();
    }
}
