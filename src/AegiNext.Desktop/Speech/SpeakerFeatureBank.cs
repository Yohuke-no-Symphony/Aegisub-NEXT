using AegiNext.Media.Analysis;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerFeatureBank
{
    internal const int BANDS = 80;
    private const int FRAME = 400;
    private const int STRIDE = 160;
    private const int FFT = 512;
    private const float LOG_FLOOR = 1.1920929e-7f;
    private static readonly float[] window = Enumerable.Range(0, FRAME)
        .Select(index => (float)Math.Pow(0.5 - 0.5 * Math.Cos(2 * Math.PI * index / (FRAME - 1)), 0.85))
        .ToArray();
    private static readonly (int Index, float Weight)[][] filters = CreateFilters(-400);
    private static readonly (int Index, float Weight)[][] sondFilters = CreateFilters(0);
    private readonly SpectrumTransform transform = new(FFT);

    internal static int FrameCount(int sampleCount) => (sampleCount + STRIDE / 2) / STRIDE;

    internal float[] Extract(ReadOnlySpan<float> samples, bool normalizedSamples, bool subtractMean)
    {
        var features = new float[FrameCount(samples.Length) * BANDS];
        Extract(samples, normalizedSamples, subtractMean, features);
        return features;
    }

    // SOND and its x-vector encoder use Kaldi's default snip_edges and Nyquist cutoff.
    internal float[] ExtractSond(ReadOnlySpan<float> samples)
    {
        var features = new float[(1 + (samples.Length - FRAME) / STRIDE) * BANDS];
        Extract(samples, false, false, features, snip: true);
        return features;
    }

    internal void Extract(ReadOnlySpan<float> samples, bool normalizedSamples, bool subtractMean, Span<float> features,
        bool snip = false)
    {
        var count = snip ? 1 + (samples.Length - FRAME) / STRIDE : FrameCount(samples.Length);
        if (samples.Length < FRAME || features.Length != count * BANDS)
        {
            throw new ArgumentException("Speaker embedding requires at least one feature frame.", nameof(samples));
        }
        var frames = features.Length / BANDS;
        Span<float> signal = stackalloc float[FFT];
        signal[FRAME..].Clear();
        Span<double> power = stackalloc double[FFT / 2 + 1];
        for (var frame = 0; frame < frames; frame++)
        {
            var start = frame * STRIDE + (snip ? 0 : (STRIDE - FRAME) / 2);
            var mean = 0f;
            for (var index = 0; index < FRAME; index++)
            {
                var source = start + index;
                source = source < 0 ? -1 - source : source >= samples.Length ? 2 * samples.Length - 1 - source : source;
                signal[index] = normalizedSamples ? samples[source] : samples[source] * 32768f;
                mean += signal[index];
            }
            mean /= FRAME;
            var previous = signal[0] - mean;
            for (var index = 0; index < FRAME; index++)
            {
                var sample = signal[index] - mean;
                signal[index] = (sample - 0.97f * previous) * window[index];
                previous = sample;
            }

            transform.PowerUnwindowed(signal, power);
            for (var band = 0; band < BANDS; band++)
            {
                var energy = 0d;
                foreach (var (index, weight) in (snip ? sondFilters : filters)[band])
                {
                    energy += power[index] * weight;
                }
                features[frame * BANDS + band] = MathF.Log(MathF.Max(LOG_FLOOR, (float)energy));
            }
        }

        if (subtractMean)
        {
            for (var band = 0; band < BANDS; band++)
            {
                var sum = 0d;
                for (var offset = band; offset < features.Length; offset += BANDS)
                {
                    sum += features[offset];
                }
                var mean = (float)(sum / frames);
                for (var offset = band; offset < features.Length; offset += BANDS)
                {
                    features[offset] -= mean;
                }
            }
        }
    }

    private static (int Index, float Weight)[][] CreateFilters(int offset)
    {
        static double Mel(double frequency) => 1127 * Math.Log(1 + frequency / 700);
        var low = Mel(20);
        var step = (Mel(SpeakerWaveFile.SAMPLE_RATE / 2 + offset) - low) / (BANDS + 1);
        var result = new (int, float)[BANDS][];
        for (var band = 0; band < BANDS; band++)
        {
            var center = low + (band + 1) * step;
            var filter = new List<(int, float)>();
            for (var bin = 0; bin < FFT / 2; bin++)
            {
                var mel = Mel((double)bin * SpeakerWaveFile.SAMPLE_RATE / FFT);
                var weight = 1 - Math.Abs(mel - center) / step;
                if (weight > 0)
                {
                    filter.Add((bin, (float)weight));
                }
            }
            result[band] = filter.ToArray();
        }
        return result;
    }
}
