namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerVoiceMatcher
{
    private readonly string name;
    private readonly float[][] vectors;
    private readonly double?[] peers;
    private readonly Guid? version;
    private readonly bool[]? originals;

    internal SpeakerVoiceMatcher(string name, float[][] vectors, SpeakerVoiceTemplate? model = null)
    {
        this.name = name;
        this.vectors = vectors;
        version = model?.ModelVersionId;
        if (model is not null)
        {
            var available = model.AvailableHashes.ToHashSet(StringComparer.Ordinal);
            originals = model.SampleHashes.Select(available.Contains).ToArray();
            if (model.PeerScores is { } scores && scores.Length == vectors.Length)
            {
                peers = scores;
                Centroid = model.Centroid;
                return;
            }
        }

        var sum = new float[vectors[0].Length];
        foreach (var vector in vectors)
        {
            if (vector.Length != sum.Length)
            {
                throw new InvalidDataException("Incompatible speaker embedding dimensions.");
            }
            for (var i = 0; i < sum.Length; i++)
            {
                sum[i] += vector[i];
            }
        }
        peers = new double?[vectors.Length];
        var others = new float[sum.Length];
        for (var index = 0; index < vectors.Length; index++)
        {
            var vector = vectors[index];
            for (var i = 0; i < sum.Length; i++)
            {
                others[i] = sum[i] - vector[i];
            }
            if (SpeakerAcousticProfile.Normalize(others))
            {
                peers[index] = SpeakerAcousticProfile.Similarity(vector, others);
            }
        }
        Centroid = model?.Centroid ?? (SpeakerAcousticProfile.Normalize(sum) ? sum : null);
    }

    internal float[]? Centroid { get; }

    internal SpeakerMatchCandidate Verify(Guid id, double score, float[] vector, double threshold,
        List<SpeakerSampleEvidence>? evidence)
    {
        var best = -1d;
        var supporting = 0;
        var source = version.HasValue ? "model" : "sample";
        for (var i = 0; i < vectors.Length; i++)
        {
            var similarity = SpeakerAcousticProfile.Similarity(vector, vectors[i]);
            best = Math.Max(best, similarity);
            if (similarity >= threshold)
            {
                supporting++;
            }
            evidence?.Add(new(id, i, similarity, peers[i], source, version, originals?[i] ?? true));
        }
        return new(id, name, score, best, supporting, vectors.Length, Source: source, ModelVersionId: version);
    }
}
