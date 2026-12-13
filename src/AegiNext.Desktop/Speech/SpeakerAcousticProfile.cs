namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerAcousticProfile(int index)
{
    internal int Index { get; } = index;
    internal float[]? Embedding { get; private set; }
    internal bool IsSentence { get; init; }
    internal List<(long Start, long End)> Intervals { get; } = [];
    internal float[]? CleanReference { get; set; }
    private float[]? sum;
    internal long EvidenceSamples { get; private set; }
    internal List<float[]> Observations { get; } = [];

    internal void Observe(float[] embedding, int samples, long startSample = -1)
    {
        sum ??= new float[embedding.Length];
        if (embedding.Length != sum.Length)
        {
            throw new InvalidDataException("Incompatible speaker embedding dimensions.");
        }
        for (var index = 0; index < sum.Length; index++)
        {
            sum[index] += embedding[index];
        }

        var mean = sum.ToArray();
        Embedding = Normalize(mean) ? mean : null;
        EvidenceSamples += samples;
        Observations.Add(embedding);
        Intervals.Add((startSample, startSample + samples));
    }

    internal static bool Normalize(float[] value)
    {
        var norm = Math.Sqrt(value.Sum(component => (double)component * component));
        if (!double.IsFinite(norm) || norm < 1e-8)
        {
            return false;
        }
        for (var i = 0; i < value.Length; i++)
        {
            value[i] = (float)(value[i] / norm);
        }
        return true;
    }

    internal static double Similarity(float[]? a, float[]? b)
    {
        if (a is null || b is null || a.Length != b.Length)
        {
            return -1;
        }
        double dot = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += (double)a[i] * b[i];
        }
        return Math.Clamp(dot, -1, 1);
    }
}
