namespace AegiNext.Desktop.Tests.Controllers;

/// <summary>The system has explicitly enabled the verification of the real preview link related to the user's original image.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class OriginalVideoCompatibilityFactAttribute : FactAttribute
{
    /// <summary>The native test and the original path must be explicitly specified at the same time; paths that are disabled will fail.</summary>
    public OriginalVideoCompatibilityFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("AEGINEXT_RUN_DECODER_TESTS") != "1" ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AEGINEXT_COMPATIBILITY_MEDIA_PATH")))
        {
            Skip = "Requires AEGINEXT_RUN_DECODER_TESTS=1 and AEGINEXT_COMPATIBILITY_MEDIA_PATH.";
        }
    }
}
