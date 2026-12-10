namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerAcousticProfile(int index)
{
    internal int Index { get; } = index;
    internal float[]? Embedding { get; private set; }
    internal float[]? CleanReference { get; set; }
    private int observations;

    internal void Observe(float[]? embedding)
    {
        if (embedding is null)
        {
            return;
        }
        if (Embedding is null)
        {
            Embedding = embedding.ToArray();
        }
        else
        {
            for (var i = 0; i < Embedding.Length; i++)
            {
                Embedding[i] = (Embedding[i] * observations + embedding[i]) / (observations + 1);
            }
            Normalize(Embedding);
        }
        observations++;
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
