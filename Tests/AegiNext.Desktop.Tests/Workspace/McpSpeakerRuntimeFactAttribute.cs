namespace AegiNext.Desktop.Tests.Workspace;

internal sealed class McpSpeakerRuntimeFactAttribute : FactAttribute
{
    public McpSpeakerRuntimeFactAttribute(bool requireKoumori = false)
    {
        if (new[] { "AEGINEXT_SPEAKER_TEST_WAV", "AEGINEXT_SPEAKER_TEST_SEGMENTATION", "AEGINEXT_SPEAKER_TEST_EMBEDDING" }
            .Any(key => !File.Exists(Environment.GetEnvironmentVariable(key))))
        {
            Skip = "Requires a 30-second speech WAV, pyannote 3.0 segmentation, and CAM++ embedding models.";
        }
        else if (requireKoumori && !File.Exists(Path.Combine(
            Environment.GetEnvironmentVariable("AEGINEXT_SPEAKER_TEST_KOUMORI") ?? string.Empty, "manifest.json")))
        {
            Skip = "Requires a Koumori package in AEGINEXT_SPEAKER_TEST_KOUMORI.";
        }
    }
}
