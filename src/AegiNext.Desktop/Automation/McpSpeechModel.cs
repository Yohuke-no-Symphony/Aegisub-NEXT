namespace AegiNext.Desktop.Automation;

internal sealed record McpSpeechModel(string Id, string DisplayName, long ByteLength, string Sha256, bool Featured = false)
{
    internal string FileName => $"ggml-{Id}.bin";
    internal bool EnglishOnly => Id.Contains(".en", StringComparison.Ordinal);
}
