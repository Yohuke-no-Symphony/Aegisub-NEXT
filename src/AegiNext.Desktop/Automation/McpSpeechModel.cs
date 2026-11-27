namespace AegiNext.Desktop.Automation;

internal sealed record McpSpeechModel(string Id, string DisplayName, long ByteLength, string Sha256,
    bool Featured = false, bool LocalEnglishOnly = false)
{
    internal const string LOCAL_PREFIX = "local-";
    internal bool IsLocal => Id.StartsWith(LOCAL_PREFIX, StringComparison.Ordinal);
    internal string FileName => IsLocal ? $"{Id}.bin" : $"ggml-{Id}.bin";
    internal bool EnglishOnly => IsLocal ? LocalEnglishOnly : Id.Contains(".en", StringComparison.Ordinal);
}
