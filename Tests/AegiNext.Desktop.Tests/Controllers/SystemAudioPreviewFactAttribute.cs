namespace AegiNext.Desktop.Tests.Controllers;

/// <summary>Explicitly enabled for real-time video decoding and silent mode verification with system audio devices.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class SystemAudioPreviewFactAttribute : FactAttribute
{
    /// <summary>There are three test switches required: native decoding, audio integration, and system output.</summary>
    public SystemAudioPreviewFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("AEGINEXT_RUN_DECODER_TESTS") != "1" ||
            Environment.GetEnvironmentVariable("AEGINEXT_RUN_AUDIO_TESTS") != "1" ||
            Environment.GetEnvironmentVariable("AEGINEXT_RUN_SYSTEM_AUDIO_TESTS") != "1")
        {
            Skip = "Requires native decoder/audio libraries, FFmpeg, and AEGINEXT_RUN_DECODER_TESTS=1, AEGINEXT_RUN_AUDIO_TESTS=1, AEGINEXT_RUN_SYSTEM_AUDIO_TESTS=1.";
        }
    }
}
