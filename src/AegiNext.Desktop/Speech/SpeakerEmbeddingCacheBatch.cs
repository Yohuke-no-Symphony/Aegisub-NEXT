namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerEmbeddingCacheBatch(Guid Generation, int Dimension, IReadOnlyDictionary<string, string> Keys)
{
    internal Dictionary<string, float[]> Hits { get; } = new(StringComparer.Ordinal);
}
