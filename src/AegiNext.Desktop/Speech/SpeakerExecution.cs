using System.Text.Json;
using AegiNext.Inference;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerExecution(InferenceBackend backend)
{
    internal const string SEGMENTATION = "speaker.segmentation";
    internal const string EMBEDDING = "speaker.embedding";
    internal const string CONTEXT = "speaker.context";
    internal const string SOND = "speaker.sond";
    internal const string EXTRACTION = "speaker.voxlock";
    private const string CORE_ML_PROVIDER = "CoreMLExecutionProvider";
    private readonly Dictionary<string, StageExecution> completed = new(StringComparer.Ordinal);

    internal InferenceBackend Backend => backend;

    internal string Configure(string stage)
    {
        if (backend != InferenceBackend.CoreML)
        {
            return "cpu";
        }

        // MLProgram changes CAM++ embeddings on Apple Silicon. NeuralNetwork preserves the CPU voice identity.
        var config = stage + ".conf";
        File.WriteAllText(config, $"ProfilingFilePrefix={stage}\nMLComputeUnits=ALL\nModelFormat=NeuralNetwork\n");
        return "coreml:" + config;
    }

    internal void RecordNative(string stage)
    {
        if (backend == InferenceBackend.CoreML && stage is EMBEDDING or CONTEXT)
        {
            completed[stage] = new(stage, backend, CORE_ML_PROVIDER, false);
        }
        else
        {
            completed[stage] = new(stage, InferenceBackend.Cpu, "CPUExecutionProvider", true);
        }
    }

    internal void RecordEmbedding(StageExecution? execution)
    {
        if (execution is not { Stage: EMBEDDING })
        {
            throw new InferenceBackendException("Missing speaker embedding execution evidence.");
        }
        execution.Require(backend);
        completed[EMBEDDING] = execution;
    }

    internal async Task<IReadOnlyList<StageExecution>> CompleteAsync()
    {
        var result = new List<StageExecution>();
        foreach (var stage in completed.Values)
        {
            if (stage.Verified)
            {
                result.Add(stage);
                continue;
            }

            var verified = false;
            foreach (var profile in Directory.EnumerateFiles(".", stage.Stage + "_*.json"))
            {
                await using var stream = File.OpenRead(profile);
                if (await HasCoreMLExecutionAsync(stream).ConfigureAwait(false))
                {
                    verified = true;
                    break;
                }
            }
            if (!verified)
            {
                throw new InferenceBackendException($"No Core ML execution was recorded for {stage.Stage}.");
            }
            result.Add(stage with { Verified = true });
        }
        return result;
    }

    internal static async Task<bool> HasCoreMLExecutionAsync(Stream profile)
    {
        try
        {
            await foreach (var item in JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(profile).ConfigureAwait(false))
            {
                if (OnnxBackendSession.IsComputeKernel(item, CORE_ML_PROVIDER))
                {
                    return true;
                }
            }
            return false;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            throw new InferenceBackendException("Invalid Core ML execution profile.", error);
        }
    }
}
