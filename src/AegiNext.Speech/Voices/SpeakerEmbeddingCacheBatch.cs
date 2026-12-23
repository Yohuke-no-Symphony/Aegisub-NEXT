namespace AegiNext.Speech;

public sealed record SpeakerEmbeddingCacheBatch(Guid Generation, int Dimension, IReadOnlyDictionary<string, string> Keys)
{
    public Dictionary<string, float[]> Hits { get; } = new(StringComparer.Ordinal);
}
