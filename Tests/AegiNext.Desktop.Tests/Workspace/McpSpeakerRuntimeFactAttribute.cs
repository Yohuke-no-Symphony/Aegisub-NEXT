using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Inference;

namespace AegiNext.Desktop.Tests.Workspace;

internal sealed class McpSpeakerRuntimeFactAttribute : FactAttribute
{
    internal static InferenceBackend? Backend => Enum.TryParse<InferenceBackend>(
        Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_BACKEND"), true, out var selected) ? selected : null;

    public McpSpeakerRuntimeFactAttribute(bool requireKoumori = false, bool requireAccelerator = false)
    {
        if (new[] { "AEGINEXT_SPEAKER_TEST_WAV", "AEGINEXT_SPEAKER_TEST_EMBEDDING" }
            .Any(key => !File.Exists(Environment.GetEnvironmentVariable(key))) ||
            new[] { SpeakerModelCatalog.Nemotron, SpeakerModelCatalog.Sond }.Any(package => package.Files.Any(file =>
                !SpeakerModelCatalog.IsComplete(Path.Combine(SpeakerModelCatalog.ApplicationModelsDirectory,
                    package.Id, file.Name), file))))
        {
            Skip = "Requires a 30-second speech WAV, Nemotron 3, SOND + SV and CAM++ models.";
        }
        else if (requireKoumori && !File.Exists(Path.Combine(
            Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_KOUMORI") ?? string.Empty, "manifest.json")))
        {
            Skip = "Requires a Koumori package in AEGINEXT_SPEAKER_TEST_KOUMORI.";
        }
        else if (requireAccelerator && Backend is null or InferenceBackend.Cpu)
        {
            Skip = "Set AEGINEXT_SPEAKER_TEST_BACKEND to CoreML, Npu or Gpu on a compatible machine.";
        }
    }
}
