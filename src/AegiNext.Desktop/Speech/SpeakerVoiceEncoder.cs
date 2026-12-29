using AegiNext.Inference;
using Microsoft.ML.OnnxRuntime;
using SherpaOnnx;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerVoiceEncoder(string embedding, SpeakerExecution execution, bool limitGpuShapes = false) : IDisposable
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    private readonly SpeakerEmbeddingExtractor extractor = new(new()
    {
        Model = embedding,
        NumThreads = 2,
        Provider = execution.Configure(SpeakerExecution.EMBEDDING)
    });
    private SpeakerOnnxEncoder? accelerated;
    private readonly SpeakerGpuReviewLayout? layout = limitGpuShapes && execution.Backend == InferenceBackend.Gpu
        ? new() : null;

    internal float[]?[] EmbedWindows(IReadOnlyList<float[]> windows)
    {
        if (execution.Backend != InferenceBackend.Gpu)
        {
            return windows.Select(Embed).ToArray();
        }
        try
        {
            layout?.BeginWindows();
            accelerated ??= new(embedding, execution.Backend);
            return accelerated.EmbedWindows(windows, EmbedNative, execution);
        }
        catch (Exception error) when (error is OnnxRuntimeException or TypeInitializationException or DllNotFoundException)
        {
            throw new InferenceBackendException("Could not compute the speaker window batch on GPU.", error);
        }
    }

    internal float[]? EmbedContext(float[] samples) => Encode(samples, context: true);

    internal float[]? EmbedReference(float[] samples) => Encode(samples, enrollment: true);

    internal float[]? Embed(float[] samples) => Encode(samples);

    // Very short observations are for comparing overlap candidates only. Keep
    // the half-second minimum for solo enrollment and the main clustering pass.
    internal float[]? EmbedOverlap(float[] samples)
    {
        if (samples.Length < SpeakerTimingAlignment.MINIMUM_SAMPLES || !HasSignal(samples))
        {
            return null;
        }
        var vector = EmbedNative(samples);
        if (vector is not null)
        {
            execution.RecordNative(SpeakerExecution.EMBEDDING);
        }
        return vector;
    }

    private float[]? Encode(float[] samples, bool context = false, bool enrollment = false)
    {
        if (samples.Length < RATE / 2 || !HasSignal(samples))
        {
            return null;
        }
        // This boundary also covers profile selection, uncached enrollment and stem
        // verification. Preserve each irregular clip exactly on the native encoder.
        var nativeContext = layout is not null && (context || !layout.AcceptsSingle(samples.Length, enrollment));
        if (!nativeContext && execution.Backend is (InferenceBackend.Gpu or InferenceBackend.Npu))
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
            execution.RecordNative(nativeContext ? SpeakerExecution.CONTEXT : SpeakerExecution.EMBEDDING);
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
