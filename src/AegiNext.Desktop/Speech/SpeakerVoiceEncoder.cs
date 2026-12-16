using SherpaOnnx;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerVoiceEncoder(string embedding) : IDisposable
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    private readonly SpeakerEmbeddingExtractor extractor = new(new() { Model = embedding, NumThreads = 2 });

    internal float[]? Embed(float[] samples)
    {
        if (samples.Length < RATE / 2 || !HasSignal(samples))
        {
            return null;
        }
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

    public void Dispose() => extractor.Dispose();
}
