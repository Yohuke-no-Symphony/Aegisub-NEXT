using System.Numerics;

namespace AegiNext.Speech;

// A point can stand for many independent probes. Keep the length of its
// arithmetic mean: normalizing it would change the weighted SSE objective.
internal static class NemotronWeightedKMeans
{
    internal readonly record struct Point(float[] Vector, int Weight = 1);

    internal static float[] Mean(IEnumerable<float[]> vectors)
    {
        using var input = vectors.GetEnumerator();
        if (!input.MoveNext())
        {
            throw new ArgumentException("Empty speaker cluster.", nameof(vectors));
        }
        var sum = (float[])input.Current.Clone();
        var count = 1;
        while (input.MoveNext())
        {
            Add(sum, input.Current, 1);
            count++;
        }
        Scale(sum, count);
        return sum;
    }

    internal static int[] Fit(Point[] points, int count, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (count >= points.Length)
        {
            return Enumerable.Range(0, points.Length).ToArray();
        }
        if (count <= 1)
        {
            return new int[points.Length];
        }

        var random = new Random(42);
        var bestCost = double.PositiveInfinity;
        var best = new int[points.Length];
        var assignments = new int[points.Length];
        var distances = new double[points.Length];
        var weights = new double[points.Length];
        var totals = new int[count];
        var centers = Enumerable.Range(0, count).Select(_ => new float[points[0].Vector.Length]).ToArray();
        // Spend more starts on the small roster problem than on long recordings.
        var starts = (int)Math.Clamp(50000L / (points.Length * (long)count), 2, count == 2 ? 20 : 50);
        for (var start = 0; start < starts; start++)
        {
            Array.Fill(assignments, -1);
            Array.Fill(distances, 1d);
            for (var c = 0; c < count; c++)
            {
                token.ThrowIfCancellationRequested();
                double sum = 0;
                for (var i = 0; i < points.Length; i++)
                {
                    weights[i] = distances[i] * points[i].Weight;
                    sum += weights[i];
                }
                var target = random.NextDouble() * sum;
                var pick = 0;
                while (pick < points.Length - 1 && (target -= weights[pick]) >= 0)
                {
                    pick++;
                }
                points[pick].Vector.CopyTo(centers[c], 0);
                for (var i = 0; i < points.Length; i++)
                {
                    var distance = Distance(points[i].Vector, centers[c]);
                    distances[i] = c == 0 ? distance : Math.Min(distance, distances[i]);
                }
            }

            for (var iteration = 0; iteration < 48; iteration++)
            {
                var changed = false;
                double cost = 0;
                for (var i = 0; i < points.Length; i++)
                {
                    if ((i & 63) == 0)
                    {
                        token.ThrowIfCancellationRequested();
                    }
                    var closest = 0;
                    var min = Distance(points[i].Vector, centers[0]);
                    for (var c = 1; c < centers.Length; c++)
                    {
                        var distance = Distance(points[i].Vector, centers[c]);
                        if (distance < min)
                        {
                            min = distance;
                            closest = c;
                        }
                    }
                    cost += min * points[i].Weight;
                    changed |= assignments[i] != closest;
                    assignments[i] = closest;
                }
                if (cost < bestCost)
                {
                    bestCost = cost;
                    assignments.CopyTo(best, 0);
                }
                if (!changed)
                {
                    break;
                }
                Array.Clear(totals);
                for (var i = 0; i < points.Length; i++)
                {
                    var c = assignments[i];
                    if (totals[c] == 0)
                    {
                        Array.Clear(centers[c]);
                    }
                    totals[c] += points[i].Weight;
                    Add(centers[c], points[i].Vector, points[i].Weight);
                }
                for (var c = 0; c < count; c++)
                {
                    if (totals[c] > 0)
                    {
                        Scale(centers[c], totals[c]);
                    }
                }
            }
        }
        return best;
    }

    private static void Add(float[] sum, float[] vector, int weight)
    {
        for (var d = 0; d < sum.Length; d++)
        {
            sum[d] += vector[d] * weight;
        }
    }

    private static void Scale(float[] sum, int count)
    {
        for (var d = 0; d < sum.Length; d++)
        {
            sum[d] /= count;
        }
    }

    private static double Distance(float[] a, float[] b)
    {
        var d = 0;
        var sum = Vector<float>.Zero;
        for (; d + Vector<float>.Count <= a.Length; d += Vector<float>.Count)
        {
            var v = new Vector<float>(a, d) - new Vector<float>(b, d);
            sum += v * v;
        }
        double result = Vector.Sum(sum);
        for (; d < a.Length; d++)
        {
            var v = a[d] - b[d];
            result += v * v;
        }
        return result;
    }
}
