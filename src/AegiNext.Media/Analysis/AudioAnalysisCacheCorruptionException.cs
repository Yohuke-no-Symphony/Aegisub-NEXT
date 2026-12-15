namespace AegiNext.Media.Analysis;

/// <summary>It indicates that the attempt to read the audio cache failed. The cache has become invalid for the current session, and it can be rebuilt again.</summary>
public sealed class AudioAnalysisCacheCorruptionException : IOException
{
    /// <summary>The reasons for the failure to validate the cache during saving are recorded along with the original exceptions.</summary>
    public AudioAnalysisCacheCorruptionException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
