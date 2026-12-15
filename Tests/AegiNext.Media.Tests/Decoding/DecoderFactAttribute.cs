namespace AegiNext.Media.Tests.Decoding;

/// <summary>
/// Tests that rely on the native decoding library only run when explicitly enabled.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class DecoderFactAttribute : FactAttribute
{
    /// <summary>
    /// Reading the native decoding test switch; the environment with this feature enabled resulted in test failures.
    /// </summary>
    public DecoderFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("AEGINEXT_RUN_DECODER_TESTS") != "1")
        {
            Skip = "For native decoding tests, it is necessary to explicitly set AEGINEXT_RUN_DECODER_TESTS to 1 and prepare the decoding library as well as media tools.";
        }
    }
}
