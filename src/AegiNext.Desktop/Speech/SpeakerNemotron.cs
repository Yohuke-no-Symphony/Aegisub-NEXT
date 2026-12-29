using System.Runtime.InteropServices;
using System.Security.Cryptography;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Media.Analysis;
using Microsoft.ML.OnnxRuntime;

namespace AegiNext.Desktop.Speech;

// The offline export consumes Slaney log-Mel frames. It is stateful even in offline mode.
internal static class SpeakerNemotron
{
    internal const int HOP = NemotronActivity.HOP;
    internal const int TRACKS = NemotronActivity.TRACKS;
    internal const int WINDOW = 3040;
    internal const int ADVANCE = 2720;
    internal const int BANDS = 128;
    internal const string OUTPUT = "activity.f32";
    internal static string Model => Path.Combine(SpeakerModelCatalog.ApplicationModelsDirectory,
        SpeakerModelCatalog.Nemotron.Id, SpeakerModelCatalog.Nemotron.Files[0].Name);

    internal static InferenceSession Open(string path)
    {
        using var model = File.OpenRead(path);
        if (Convert.ToHexStringLower(SHA256.HashData(model)) != SpeakerModelCatalog.Nemotron.Files[0].Sha256)
        {
            throw new InvalidDataException("The Nemotron 3 offline model failed SHA-256 verification.");
        }
        using var options = new SessionOptions { IntraOpNumThreads = 4, InterOpNumThreads = 1 };
        return new(path, options);
    }

    internal static void Analyze(SpeakerWaveFile wave, Action<string, long, long> report)
    {
        using var session = Open(Model);
        using var stream = new FileStream(OUTPUT, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        Run(session, wave.SampleCount, wave.Read, logits => stream.Write(MemoryMarshal.AsBytes(logits)),
            (done, total) => report(SpeakerInferenceProgress.DIARIZE, done, total));
    }

    // Keep stem audio in memory. Each independent block starts with a fresh network state.
    internal static float[] AnalyzeBlock(InferenceSession session, float[] samples, Action<long, long> progress)
    {
        var scores = new float[samples.Length / HOP * TRACKS];
        var offset = 0;
        Run(session, samples.Length, (start, count) => samples.AsSpan((int)start, count).ToArray(), logits =>
        {
            logits.CopyTo(scores.AsSpan(offset));
            offset += logits.Length;
        }, progress);
        return scores;
    }

    private static void Run(InferenceSession session, long sampleCount, Func<long, int, float[]> read,
        Action<ReadOnlySpan<float>> emit, Action<long, long> progress)
    {
        using var run = new RunOptions();
        var features = new float[WINDOW * BANDS];
        var mask = new float[WINDOW];
        var cache = new float[264 * 512];
        var probabilities = new float[264 * TRACKS];
        var fifo = new float[40 * 512];
        var cacheFrames = new long[1];
        var fifoFrames = new long[1];
        var compressed = new long[1];
        var valid = new long[1];
        using var f = OrtValue.CreateTensorValueFromMemory(features, [1, WINDOW, BANDS]);
        using var m = OrtValue.CreateTensorValueFromMemory(mask, [1, WINDOW]);
        using var c = OrtValue.CreateTensorValueFromMemory(cache, [1, 264, 512]);
        using var p = OrtValue.CreateTensorValueFromMemory(probabilities, [1, 264, TRACKS]);
        using var q = OrtValue.CreateTensorValueFromMemory(fifo, [1, 40, 512]);
        using var cn = OrtValue.CreateTensorValueFromMemory(cacheFrames, []);
        using var qn = OrtValue.CreateTensorValueFromMemory(fifoFrames, []);
        using var flag = OrtValue.CreateTensorValueFromMemory(compressed, []);
        using var length = OrtValue.CreateTensorValueFromMemory(valid, []);
        string[] inputs = ["input_features", "attention_mask", "cache_embeds", "cache_probs", "fifo",
            "num_cache_frames", "num_fifo_frames", "is_compressed", "num_input_frames"];
        string[] outputs = ["logits", "new_cache_embeds", "new_cache_probs", "new_fifo",
            "new_num_cache_frames", "new_num_fifo_frames", "new_is_compressed"];
        var frontend = new Frontend();
        var total = sampleCount / HOP;
        progress(0, total);
        for (long start = 0; start < total; start += ADVANCE)
        {
            var count = (int)Math.Min(WINDOW, total - start);
            var advance = Math.Min(count, ADVANCE);
            frontend.Extract(sampleCount, read, start, count, features);
            features.AsSpan(count * BANDS).Clear();
            mask.AsSpan(0, count).Fill(1);
            mask.AsSpan(count).Clear();
            valid[0] = (count + 7) / 8;
            using var result = session.Run(run, inputs, [f, m, c, p, q, cn, qn, flag, length], outputs);
            var logits = result[0].GetTensorDataAsSpan<float>()[..(advance * TRACKS)];
            foreach (var value in logits)
            {
                if (!float.IsFinite(value))
                {
                    throw new InvalidDataException("Non-finite Nemotron output.");
                }
            }
            emit(logits);
            // The next step processes the right context again. Never emit it twice.
            result[1].GetTensorDataAsSpan<float>().CopyTo(cache);
            result[2].GetTensorDataAsSpan<float>().CopyTo(probabilities);
            result[3].GetTensorDataAsSpan<float>().CopyTo(fifo);
            result[4].GetTensorDataAsSpan<long>().CopyTo(cacheFrames);
            result[5].GetTensorDataAsSpan<long>().CopyTo(fifoFrames);
            result[6].GetTensorDataAsSpan<long>().CopyTo(compressed);
            progress(start + advance, total);
        }
    }

    internal sealed class Frontend
    {
        private readonly SpectrumTransform fft = new(512);
        private static readonly float[] window = Enumerable.Range(0, 400)
            .Select(i => (float)(.5 - .5 * Math.Cos(2 * Math.PI * i / 399))).ToArray();
        private static readonly (int Bin, float Weight)[][] filters = Filters();

        internal void Extract(SpeakerWaveFile wave, long first, int count, Span<float> destination) =>
            Extract(wave.SampleCount, wave.Read, first, count, destination);

        internal void Extract(long sampleCount, Func<long, int, float[]> read, long first, int count, Span<float> destination)
        {
            // Pre-emphasize the continuous input before centering each Hann window.
            // Only the true file ends are zero padded, never a step boundary.
            var left = first * HOP - 200;
            var origin = Math.Max(0, left - 1);
            var right = Math.Min(sampleCount, (first + count - 1) * HOP + 200);
            var pcm = read(origin, checked((int)(right - origin)));
            for (var i = pcm.Length - 1; i > 0; i--)
            {
                pcm[i] -= .97f * pcm[i - 1];
            }
            Span<float> signal = stackalloc float[512];
            signal.Clear();
            Span<double> power = stackalloc double[257];
            for (var frame = 0; frame < count; frame++)
            {
                var pos = checked((int)(left - origin)) + frame * HOP;
                for (var i = 0; i < 400; i++)
                {
                    signal[i + 56] = (uint)(pos + i) < (uint)pcm.Length ? window[i] * pcm[pos + i] : 0;
                }
                fft.PowerUnwindowed(signal, power);
                for (var band = 0; band < BANDS; band++)
                {
                    var energy = 0f;
                    foreach (var (bin, weight) in filters[band])
                    {
                        energy += (float)power[bin] * weight;
                    }
                    destination[frame * BANDS + band] = MathF.Log(energy + 5.9604645e-8f);
                }
            }
        }

        private static (int, float)[][] Filters()
        {
            var step = Math.Log(6.4) / 27;
            var max = 15 + Math.Log(8) / step;
            var hz = Enumerable.Range(0, BANDS + 2).Select(i => i * max / (BANDS + 1))
                .Select(m => m < 15 ? m * 200 / 3 : 1000 * Math.Exp(step * (m - 15))).ToArray();
            var result = new (int, float)[BANDS][];
            for (var band = 0; band < BANDS; band++)
            {
                var lo = hz[band];
                var mid = hz[band + 1];
                var hi = hz[band + 2];
                var weights = new List<(int, float)>();
                for (var bin = 0; bin <= 256; bin++)
                {
                    var freq = bin * 16000d / 512;
                    var weight = Math.Min((freq - lo) / (mid - lo), (hi - freq) / (hi - mid));
                    if (weight > 0)
                    {
                        weights.Add((bin, (float)((float)weight * 2d / (hi - lo))));
                    }
                }
                result[band] = weights.ToArray();
            }
            return result;
        }
    }
}
