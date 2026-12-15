namespace AegiNext.Media.Tests.Audio;

/// <summary>Integrated tests that require a native audio library only run when explicitly enabled.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AudioFactAttribute : FactAttribute
{
    /// <summary>The missing native libraries or media tools must be reported as a failure after enabling the feature.</summary>
    public AudioFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("AEGINEXT_RUN_AUDIO_TESTS") != "1")
        {
            Skip = "For audio integration testing, set AEGINEXT_RUN_AUDIO_TESTS to 1 and prepare a native audio library along with AEGINEXT_FFMPEG_PATH.";
        }
    }
}
