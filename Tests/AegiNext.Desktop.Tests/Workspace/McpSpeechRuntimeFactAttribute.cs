namespace AegiNext.Desktop.Tests.Workspace;

internal sealed class McpSpeechRuntimeFactAttribute : FactAttribute
{
    public McpSpeechRuntimeFactAttribute(bool requireAlternate = false, bool requireCustom = false)
    {
        if (Environment.GetEnvironmentVariable("AEGINEXT_RUN_MCP_SPEECH_TESTS") != "1")
        {
            Skip = "Requires explicitly configured AEGINEXT_WHISPER_PATH, AEGINEXT_WHISPER_TEST_MODEL, and AEGINEXT_WHISPER_TEST_MEDIA.";
        }
        else if (requireAlternate && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AEGINEXT_WHISPER_TEST_ALTERNATE_MODEL")))
        {
            Skip = "Requires AEGINEXT_WHISPER_TEST_ALTERNATE_MODEL for model switching.";
        }
        else if (requireCustom && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AEGINEXT_WHISPER_TEST_CUSTOM_MODEL")))
        {
            Skip = "Requires AEGINEXT_WHISPER_TEST_CUSTOM_MODEL for compatible local model import.";
        }
    }
}
