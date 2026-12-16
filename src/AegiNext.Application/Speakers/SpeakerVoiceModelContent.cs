using System.Collections.Immutable;

namespace AegiNext.Application.Speakers;

/// <summary>Normalized training vectors and leave-one-out evidence in recording order.</summary>
public sealed record SpeakerVoiceModelContent
{
    private SpeakerVoiceModelContent()
    {
    }

    public ImmutableArray<float> Centroid { get; private init; }
    public ImmutableArray<ImmutableArray<float>> Embeddings { get; private init; }
    public ImmutableArray<string> SampleHashes { get; private init; }
    public ImmutableArray<double?> PeerScores { get; private init; }

    internal static SpeakerVoiceModelContent Build(ImmutableArray<string> hashes, ImmutableArray<ImmutableArray<float>> vectors,
        int dimension, CancellationToken cancellationToken)
    {
        if (vectors.IsDefaultOrEmpty || hashes.IsDefault || hashes.Length != vectors.Length ||
            hashes.Distinct(StringComparer.Ordinal).Count() != hashes.Length ||
            vectors.Any(vector => vector.IsDefault || vector.Length != dimension))
        {
            throw new InvalidDataException("The voice model contains missing, duplicate or incompatible training samples.");
        }
        var sum = new float[dimension];
        foreach (var vector in vectors)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var norm = Norm(vector.AsSpan());
            if (!double.IsFinite(norm) || Math.Abs(norm - 1) > 1e-5)
            {
                throw new InvalidDataException("A voice model embedding is not a finite normalized vector.");
            }
            for (var i = 0; i < dimension; i++)
            {
                sum[i] += vector[i];
            }
        }
        var peers = new float[dimension];
        var scores = ImmutableArray.CreateBuilder<double?>(vectors.Length);
        foreach (var vector in vectors)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var i = 0; i < dimension; i++)
            {
                peers[i] = sum[i] - vector[i];
            }
            if (!Normalize(peers))
            {
                scores.Add(null);
                continue;
            }
            var dot = 0d;
            for (var i = 0; i < dimension; i++)
            {
                dot += (double)vector[i] * peers[i];
            }
            scores.Add(Math.Clamp(dot, -1, 1));
        }
        if (!Normalize(sum))
        {
            throw new InvalidDataException("The voice model has no usable centroid.");
        }
        return new()
        {
            Centroid = ImmutableArray.Create(sum),
            Embeddings = vectors,
            SampleHashes = hashes,
            PeerScores = scores.MoveToImmutable()
        };
    }

    private static double Norm(ReadOnlySpan<float> vector)
    {
        var sum = 0d;
        foreach (var value in vector)
        {
            sum += (double)value * value;
        }
        return Math.Sqrt(sum);
    }

    private static bool Normalize(Span<float> vector)
    {
        var norm = Norm(vector);
        if (!double.IsFinite(norm) || norm < 1e-8)
        {
            return false;
        }
        for (var i = 0; i < vector.Length; i++)
        {
            vector[i] = (float)(vector[i] / norm);
        }
        return true;
    }
}
