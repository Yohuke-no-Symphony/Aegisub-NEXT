using System.Security.Cryptography;
using AegiNext.Desktop.Settings.Speakers;
using Microsoft.ML.OnnxRuntime;

namespace AegiNext.Desktop.Speech;

// Joint activity scores for one unpadded intersection. Unused reference rows
// are zero. An empty row can still have a nonzero logit and must not be decoded.
internal static class SpeakerSond
{
    internal const int LIMIT = NemotronMixturePlan.LIMIT;
    private const int DIM = 256;
    private static string Folder => Path.Combine(SpeakerModelCatalog.ApplicationModelsDirectory, SpeakerModelCatalog.Sond.Id);

    private static InferenceSession Load(SpeakerModelFile model)
    {
        var path = Path.Combine(Folder, model.Name);
        using var file = File.OpenRead(path);
        if (Convert.ToHexStringLower(SHA256.HashData(file)) != model.Sha256)
        {
            throw new InvalidDataException($"Invalid SOND model: {model.Name}");
        }
        using var options = new SessionOptions { IntraOpNumThreads = 2, InterOpNumThreads = 1 };
        return new(path, options);
    }

    internal static NemotronScores[] Evaluate(NemotronMixturePlan plan, SpeakerWaveFile source,
        SpeakerVoiceEncoder cam, SpeakerExecution execution, Action<long, long> progress)
    {
        using var sv = Load(SpeakerModelCatalog.SondEncoder);
        using var net = Load(SpeakerModelCatalog.SondNetwork);
        using var run = new RunOptions();
        var features = new SpeakerFeatureBank();
        var enrollments = new Dictionary<int, float[]>();
        var results = new NemotronScores[plan.Windows.Length];
        progress(0, results.Length);
        foreach (var (i, window) in plan.Windows.Index())
        {
            var samples = source.Read(window.Start, checked((int)(window.End - window.Start)));
            var profiles = new float[LIMIT * DIM];
            foreach (var (slot, index) in window.References.Index())
            {
                if (!enrollments.TryGetValue(index, out var vector))
                {
                    var voice = plan.Voices[index];
                    // Average normalized x-vectors. A splice between two
                    // unrelated utterances must not become an acoustic frame.
                    var references = voice.AudioPath is not null ? new[] { voice.Read(source) } :
                        voice.Clips.Select(c => source.Read(c.StartSample, checked((int)(c.EndSample - c.StartSample))));
                    vector = new float[DIM];
                    foreach (var clip in references)
                    {
                        var length = Math.Min(clip.Length, 8 * SpeakerWaveFile.SAMPLE_RATE);
                        var scale = (float)(.051 / Math.Max(.0001, Math.Sqrt(clip.Take(length).Average(x => (double)x * x))));
                        for (var k = 0; k < length; k++)
                        {
                            clip[k] *= scale;
                        }
                        var data = features.ExtractSond(clip.AsSpan(0, length));
                        using var input = OrtValue.CreateTensorValueFromMemory(data,
                            [1, data.Length / SpeakerFeatureBank.BANDS, SpeakerFeatureBank.BANDS]);
                        using var result = sv.Run(run, ["fbank"], [input], ["vector"]);
                        var part = result[0].GetTensorDataAsSpan<float>().ToArray();
                        if (part.Length != DIM || !SpeakerAcousticProfile.Normalize(part))
                        {
                            throw new InvalidDataException("Invalid SOND reference vector.");
                        }
                        for (var k = 0; k < DIM; k++)
                        {
                            vector[k] += part[k];
                        }
                    }
                    if (!SpeakerAcousticProfile.Normalize(vector))
                    {
                        throw new InvalidDataException("Invalid SOND reference center.");
                    }
                    enrollments.Add(index, vector);
                }
                vector.CopyTo(profiles, slot * DIM);
            }
            var fbank = features.ExtractSond(samples);
            using var frames = OrtValue.CreateTensorValueFromMemory(fbank, [1, fbank.Length / SpeakerFeatureBank.BANDS, SpeakerFeatureBank.BANDS]);
            using var refs = OrtValue.CreateTensorValueFromMemory(profiles, [1, LIMIT, DIM]);
            using var output = net.Run(run, ["fbank", "profiles"], [frames, refs], ["scores"]);
            var values = output[0].GetTensorDataAsSpan<float>()[..window.References.Length].ToArray();
            var mixture = cam.EmbedOverlap(samples);
            var cosine = window.References.Select(r =>
                SpeakerAcousticProfile.Similarity(mixture, plan.Voices[r].Center)).ToArray();
            results[i] = new(values, cosine);
            progress(i + 1, results.Length);
        }
        execution.RecordNative(SpeakerExecution.SOND);
        return results;
    }
}
