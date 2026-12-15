namespace AegiNext.Export.Tests;

/// <summary>Real export only runs when independent workers and media tools are explicitly provided.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ExportTheoryAttribute : TheoryAttribute
{
    private static readonly string[] Variables = ["AEGINEXT_EXPORT_WORKER_PATH", "AEGINEXT_FFMPEG_PATH", "AEGINEXT_FFPROBE_PATH"];

    /// <summary>Read the actual export verification environment for this round.</summary>
    public ExportTheoryAttribute()
    {
        if (Variables
            .Any(name => string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(name))))
        {
            Skip = "For actual export testing, it is necessary to explicitly provide AEGINEXT_EXPORT_WORKER_PATH, AEGINEXT_FFMPEG_PATH, and AEGINEXT_FFPROBE_PATH.";
        }
    }
}
