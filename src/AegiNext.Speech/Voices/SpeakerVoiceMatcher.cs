namespace AegiNext.Speech;

public sealed class SpeakerVoiceMatcher
{
    private readonly string name;
    private readonly float[][] vectors;
    private readonly double?[] peers;
    private readonly Guid? version;
    private readonly bool[]? originals;

    public SpeakerVoiceMatcher(string name, float[][] vectors, SpeakerVoiceTemplate? model = null)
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

    public float[]? Centroid { get; }

    // Keep the trained centroid intact. Only repeated, mutually similar samples
    // can supply an additional voice mode, never a single outlying clip.
    public float[][] AdditionalCenters() => AdditionalCenters(vectors, Centroid);

    public static float[][] AdditionalCenters(float[][] samples, float[]? centroid)
    {
        const int limit = 192;
        if (samples.Length < 4)
        {
            return [];
        }
        var pool = samples.Length <= limit ? samples : Enumerable.Range(0, limit)
            .Select(i => samples[(int)((long)i * (samples.Length - 1) / (limit - 1))]).ToArray();
        var centers = new List<float[]>();
        foreach (var group in SpeakerSessionReferences.CompleteLink(pool, .60, SpeakerAcousticProfile.Similarity)
                     .Where(group => group.Count >= (pool.Length < 10 ? 2 : 3)).OrderByDescending(group => group.Count))
        {
            if (SpeakerTurnWindows.Center(group) is not { } center ||
                SpeakerAcousticProfile.Similarity(centroid, center) >= .97 ||
                centers.Any(other => SpeakerAcousticProfile.Similarity(other, center) >= .95))
            {
                continue;
            }
            centers.Add(center);
            if (centers.Count == 6)
            {
                break;
            }
        }
        return centers.ToArray();
    }

    public SpeakerMatchCandidate Verify(Guid id, double score, float[] vector, double threshold,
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
