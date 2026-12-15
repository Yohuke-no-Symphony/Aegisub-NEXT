namespace AegiNext.Desktop.Tests.Rendering;

/// <summary>Explicitly enabled real-time decoding, transformation, and scene preview validation functions.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class PreviewQualityNativeFactAttribute : FactAttribute
{
    /// <summary>Use the existing native decoding test switch; if it is enabled, the tool will fail.</summary>
    public PreviewQualityNativeFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("AEGINEXT_RUN_DECODER_TESTS") != "1")
        {
            Skip = "Requires AEGINEXT_RUN_DECODER_TESTS=1, native decoder and AEGINEXT_FFMPEG_PATH.";
        }
    }
}
