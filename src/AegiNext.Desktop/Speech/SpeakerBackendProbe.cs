using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Inference;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerBackendProbe
{
    internal static IReadOnlyList<BackendCapability> GetCapabilities(SpeakerModelStore models)
    {
        var capabilities = GetCapabilities();
        return models.ReadActive(SpeakerModelKind.EMBEDDING) is not null ? capabilities :
            capabilities.Select(item => item.Backend == InferenceBackend.Cpu || !item.IsAvailable
                ? item : new BackendCapability(item.Backend, false, "model_unavailable")).ToArray();
    }

    internal static IReadOnlyList<BackendCapability> GetCapabilities()
    {
        if (!SpeakerNativeRuntime.IsInstalled)
        {
            return Enum.GetValues<InferenceBackend>()
                .Select(backend => new BackendCapability(backend, false, "speaker_runtime_unavailable")).ToArray();
        }

        if (OperatingSystem.IsWindows())
        {
            var capabilities = OnnxBackendProbe.GetCapabilities();
            if (!capabilities.Any(capability => capability.IsAvailable && capability.Backend != InferenceBackend.Cpu) ||
                SpeakerNativeRuntime.HasCompatibleWindowsApi())
            {
                return capabilities;
            }
            return capabilities.Select(capability => capability.Backend == InferenceBackend.Cpu || !capability.IsAvailable
                ? capability : new BackendCapability(capability.Backend, false, "speaker_runtime_incompatible")).ToArray();
        }

        // Keep sherpa's pinned Core ML runtime in the isolated worker, outside the desktop ORT process.
        var coreMl = InferenceHardware.IsAppleSilicon;
        return
        [
            new(InferenceBackend.CoreML, coreMl, coreMl ? null : "coreml_unavailable"),
            new(InferenceBackend.Cpu, true)
        ];
    }
}
