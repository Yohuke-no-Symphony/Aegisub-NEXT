namespace AegiNext.Speech;

public sealed record WhisperModel(string Id, string DisplayName, long ByteLength, string Sha256,
    bool Featured = false, bool LocalEnglishOnly = false)
{
    public const string LOCAL_PREFIX = "local-";
    public bool IsLocal => Id.StartsWith(LOCAL_PREFIX, StringComparison.Ordinal);
    public string FileName => IsLocal ? $"{Id}.bin" : $"ggml-{Id}.bin";
    public bool EnglishOnly => IsLocal ? LocalEnglishOnly : Id.Contains(".en", StringComparison.Ordinal);
}
