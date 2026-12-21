using AegiNext.Inference;
using AegiNext.Koumori;
using Microsoft.ML.OnnxRuntime;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerOnnxEncoder : IDisposable
{
    private readonly SpeakerFeatureBank features = new();
    private readonly OnnxBackendSession network;
    private readonly bool normalizeSamples;
    private readonly bool subtractMean;
    private readonly int dimension;
    private bool calibrated;

    internal SpeakerOnnxEncoder(string model, InferenceBackend backend)
    {
        using var options = new SessionOptions { IntraOpNumThreads = 2 };
        if (backend == InferenceBackend.Gpu && OperatingSystem.IsWindows())
        {
            // CAM++ uses ceil-mode pooling on variable-length audio. DirectML rejects partial final windows.
            options.AddSessionConfigEntry("session.name_based_layer_assignment", "CPU(/cam_layer/AveragePool)");
        }
        network = new(File.ReadAllBytes(model), options, backend, SpeakerExecution.EMBEDDING);
        try
        {
            var session = network.Session;
            var metadata = session.ModelMetadata.CustomMetadataMap;
            var normalization = metadata.GetValueOrDefault("feature_normalize_type", "");
            var samples = metadata.GetValueOrDefault("normalize_samples");
            if (session.InputMetadata.Count != 1 || session.OutputMetadata.Count != 1 ||
                session.InputMetadata.Values.Single().Dimensions is not [_, _, SpeakerFeatureBank.BANDS] ||
                metadata.GetValueOrDefault("sample_rate") != "16000" || normalization is not ("" or "global-mean") ||
                samples is not ("0" or "1") || !int.TryParse(metadata.GetValueOrDefault("output_dim"), out dimension) ||
                dimension <= 0)
            {
                throw new InferenceBackendException("Unsupported 3D-Speaker feature layout.");
            }

            normalizeSamples = samples == "1";
            subtractMean = normalization == "global-mean";
        }
        catch
        {
            network.Dispose();
            throw;
        }
    }

    internal float[] Embed(float[] audio, Func<float[], float[]?> reference, SpeakerExecution execution)
    {
        var input = features.Extract(audio, normalizeSamples, subtractMean);
        using var tensor = OrtValue.CreateTensorValueFromMemory(input, [1, input.Length / SpeakerFeatureBank.BANDS, SpeakerFeatureBank.BANDS]);
        using var options = new RunOptions();
        using var outputs = network.Run(options, network.Session.InputNames, [tensor], network.Session.OutputNames, CancellationToken.None);
        var value = outputs[0].GetTensorDataAsSpan<float>().ToArray();
        if (value.Length != dimension || !SpeakerAcousticProfile.Normalize(value))
        {
            throw new InferenceBackendException("Invalid accelerated speaker embedding.");
        }
        if (!calibrated)
        {
            RequireAgreement(value, reference(audio));
            calibrated = true;
        }
        execution.RecordEmbedding(network.Execution);
        return value;
    }

    internal static void RequireAgreement(float[] result, float[]? reference)
    {
        var similarity = SpeakerAcousticProfile.Similarity(result, reference);
        if (!double.IsFinite(similarity) || similarity < 0.999)
        {
            throw new InferenceBackendException("Accelerated voice embedding disagrees with the reference model.");
        }
    }

    public void Dispose() => network.Dispose();
}
