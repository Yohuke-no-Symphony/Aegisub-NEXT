namespace AegiNext.Media.Tests.Probing;

/// <summary>
/// The real media integration is only executed when the tool path is explicitly provided. In normal tests, there will be clear reasons for skipping this process.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class MediaToolsTheoryAttribute : TheoryAttribute
{
    /// <summary>
    /// Reading the explicit tool configurations for integration testing.
    /// </summary>
    public MediaToolsTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AEGINEXT_FFPROBE_PATH")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AEGINEXT_FFMPEG_PATH")))
        {
            Skip = "For real-world media testing, it is necessary to explicitly specify AEGINEXT_FFPROBE_PATH and AEGINEXT_FFMPEG_PATH; no media tools are installed in standard builds.";
        }
    }
}
