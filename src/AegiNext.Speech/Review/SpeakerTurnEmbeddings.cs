namespace AegiNext.Speech;

// One source wave per worker. Only exact source intervals share a vector. Isolated
// voices, registration samples and short review windows never enter this cache.
internal sealed class SpeakerTurnEmbeddings(Func<long, int, float[]> read, Func<float[], float[]?> embed,
    Func<IReadOnlyList<float[]>, float[]?[]>? batch = null)
{
    private readonly Dictionary<(long Start, int Length), float[]?> vectors = [];

    internal float[] Read(long start, int count) => read(start, count);

    internal float[]?[] EmbedWindows(IReadOnlyList<float[]> samples) =>
        batch is null ? samples.Select(embed).ToArray() : batch(samples);

    internal float[]? ForTurn(SpeakerInferenceTurn turn)
    {
        var duration = turn.EndSample - turn.StartSample;
        var length = (int)Math.Min(8 * SpeakerWaveFile.SAMPLE_RATE, duration);
        return ForRange(turn.StartSample + (duration - length) / 2, length);
    }

    internal float[]? ForRange(long start, int length)
    {
        var key = (start, length);
        if (!vectors.TryGetValue(key, out var vector))
        {
            vector = embed(read(start, length));
            vectors.Add(key, vector);
        }
        return vector;
    }
}
