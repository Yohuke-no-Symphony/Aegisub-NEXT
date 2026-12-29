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
    private bool batchCalibrated;
    private float[]? windowInput;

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
        var value = Run(input, 1, 1, execution)[0];
        if (!calibrated)
        {
            RequireAgreement(value, reference(audio));
            calibrated = true;
        }
        return value;
    }

    internal float[][] EmbedWindows(IReadOnlyList<float[]> windows, Func<float[], float[]?> reference,
        SpeakerExecution execution)
    {
        const int batch = SpeakerTurnWindows.BATCH_SIZE;
        if (windows.Count is < 1 or > batch)
        {
            throw new ArgumentOutOfRangeException(nameof(windows));
        }

        // Mean normalization belongs to each individual window. Reuse a single tensor shape even
        // at the tail so DirectML does not compile a different graph for every partial batch.
        var frames = SpeakerFeatureBank.FrameCount(SpeakerTurnWindows.WIDTH);
        var stride = frames * SpeakerFeatureBank.BANDS;
        var input = windowInput ??= new float[batch * stride];
        for (var i = 0; i < windows.Count; i++)
        {
            if (windows[i].Length != SpeakerTurnWindows.WIDTH)
            {
                throw new ArgumentException("Unexpected speaker review window length.", nameof(windows));
            }
            features.Extract(windows[i], normalizeSamples, subtractMean, input.AsSpan(i * stride, stride));
        }
        for (var i = windows.Count; i < batch; i++)
        {
            input.AsSpan(0, stride).CopyTo(input.AsSpan(i * stride, stride));
        }

        var vectors = Run(input, batch, windows.Count, execution);
        if (!batchCalibrated)
        {
            RequireAgreement(vectors[0], reference(windows[0]));
            if (windows.Count > 1)
            {
                RequireAgreement(vectors[^1], reference(windows[^1]));
            }
            batchCalibrated = true;
        }
        return vectors;
    }

    private float[][] Run(float[] input, int batch, int count, SpeakerExecution execution)
    {
        using var tensor = OrtValue.CreateTensorValueFromMemory(input,
            [batch, input.Length / batch / SpeakerFeatureBank.BANDS, SpeakerFeatureBank.BANDS]);
        using var options = new RunOptions();
        using var outputs = network.Run(options, network.Session.InputNames, [tensor], network.Session.OutputNames, CancellationToken.None);
        var data = outputs[0].GetTensorDataAsSpan<float>();
        if (data.Length != batch * dimension)
        {
            throw new InferenceBackendException("Unexpected speaker embedding batch size.");
        }
        var vectors = new float[count][];
        for (var i = 0; i < count; i++)
        {
            vectors[i] = data.Slice(i * dimension, dimension).ToArray();
            if (!SpeakerAcousticProfile.Normalize(vectors[i]))
            {
                throw new InferenceBackendException("Invalid accelerated speaker embedding.");
            }
        }
        execution.RecordEmbedding(network.Execution);
        return vectors;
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
