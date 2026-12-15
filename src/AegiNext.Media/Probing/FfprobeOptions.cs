namespace AegiNext.Media.Probing;

/// <summary>
/// Explicitly specify the detection tools and the resource boundaries for each sub-process call.
/// </summary>
public sealed record FfprobeOptions
{
    /// <summary>
    /// Create the detection configuration. The tool path must be complete; no PATH rollback will occur.
    /// </summary>
    public FfprobeOptions(string executablePath, TimeSpan? timeout = null,
        int maximumOutputCharacters = 16 * 1024 * 1024, int maximumErrorCharacters = 64 * 1024)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        if (!Path.IsPathFullyQualified(executablePath))
        {
            throw new ArgumentException("ffprobe must use an absolute path.", nameof(executablePath));
        }

        var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(30);
        if (effectiveTimeout <= TimeSpan.Zero || effectiveTimeout > TimeSpan.FromMinutes(10))
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), "The probing timeout must be between 0 and 10 minutes.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumOutputCharacters);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumErrorCharacters);
        ExecutablePath = Path.GetFullPath(executablePath);
        Timeout = effectiveTimeout;
        MaximumOutputCharacters = maximumOutputCharacters;
        MaximumErrorCharacters = maximumErrorCharacters;
    }

    public string ExecutablePath { get; }

    public TimeSpan Timeout { get; }

    public int MaximumOutputCharacters { get; }

    public int MaximumErrorCharacters { get; }

    /// <summary>Retain the complete information about the source files, including their containers, streams, chapters, and program details. This information can be displayed in the media information panel.</summary>
    public bool IncludeSourceMetadata { get; init; }
}
