namespace AegiNext.Inference;

/// <summary>Applies fixed platform priorities to a snapshot of compatible backends.</summary>
public static class InferenceBackendSelector
{
    /// <summary>Selects a ready backend, preserving an explicit choice even when it fails.</summary>
    public static InferenceBackend Select(InferenceBackend? preference, IReadOnlyList<BackendCapability> capabilities)
    {
        return Select(preference, capabilities, InferenceHardware.IsAppleSilicon);
    }

    /// <summary>Selects a backend for a given platform without probing or downloading anything.</summary>
    public static InferenceBackend Select(InferenceBackend? preference, IReadOnlyList<BackendCapability> capabilities,
        bool isAppleSilicon)
    {
        ReadOnlySpan<InferenceBackend> order =
        [
            isAppleSilicon ? InferenceBackend.CoreML : InferenceBackend.Npu,
            InferenceBackend.Gpu,
            InferenceBackend.Cpu
        ];
        foreach (var backend in order)
        {
            if (preference is not null && backend != preference)
            {
                continue;
            }

            var capability = capabilities.FirstOrDefault(candidate => candidate.Backend == backend);
            if (capability?.IsAvailable == true)
            {
                return backend;
            }
            if (preference is not null)
            {
                throw new InferenceBackendException(capability?.Reason ?? $"{backend} is unavailable.");
            }
        }
        throw new InferenceBackendException($"No compatible local inference backend for {preference?.ToString() ?? "the current model"}.");
    }
}
