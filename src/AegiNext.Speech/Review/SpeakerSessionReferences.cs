using static AegiNext.Speech.SpeakerAcousticProfile;
using static AegiNext.Speech.SpeakerTurnWindows;

namespace AegiNext.Speech;

// A read-only snapshot built before any labels are revised. Never enters the voice library or its cache.
internal sealed class SpeakerSessionReferences
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    private const int MAX_POOL = 192;
    private readonly List<(Guid Role, float[] Center)> positive = [];
    private readonly List<(Guid Role, float[] Center)> rivals = [];

    internal static SpeakerSessionReferences Build(IEnumerable<SpeakerTurnEvidence> source, long start, long end,
        SpeakerVectorSearch search, HashSet<(int, int)> conflicts)
    {
        // Bound the complete-link matrix for long streams. Exclude the entire scoring block and its neighbours.
        var pool = source.Where(e => e.CanSeed &&
                (e.Turn.EndSample <= start - 10 * RATE || e.Turn.StartSample >= end + 10 * RATE))
            .OrderBy(e => Math.Abs(e.Turn.StartSample - start)).Take(MAX_POOL).ToArray();
        var result = new SpeakerSessionReferences();
        foreach (var group in CompleteLink(pool, .50, (left, right) =>
        {
            var a = left.Turn.Speaker;
            var b = right.Turn.Speaker;
            return conflicts.Contains((Math.Min(a, b), Math.Max(a, b))) ? -1 : Similarity(left.Vector, right.Vector);
        }).Where(group => group.Count >= 3))
        {
            if (Center(group.Select(e => e.Vector).ToArray()) is not { } center)
            {
                continue;
            }
            var best = group.OrderByDescending(e => Similarity(e.Vector, center)).Take(5).ToArray();
            var rival = Center(best.Select(e => e.Vector).ToArray());
            foreach (var role in search.Roles)
            {
                var score = search.Score(center, role);
                if (score < .50 && rival is not null)
                {
                    result.rivals.Add((role, rival));
                }
                else if (score >= .65 && Reference(best, role, search) is { } reference)
                {
                    result.positive.Add((role, reference));
                }
            }
        }
        return result;
    }

    internal double Support(Guid role, float[] vector, double direct)
    {
        foreach (var reference in positive)
        {
            if (reference.Role == role)
            {
                direct = Math.Max(direct, Similarity(vector, reference.Center));
            }
        }
        return direct;
    }

    internal double Rival(Guid role, float[] vector)
    {
        var score = -1d;
        foreach (var item in rivals)
        {
            if (item.Role == role)
            {
                score = Math.Max(score, Similarity(vector, item.Center));
            }
        }
        return score;
    }

    private static float[]? Reference(SpeakerTurnEvidence[] best, Guid role, SpeakerVectorSearch search)
    {
        var kept = new List<SpeakerTurnEvidence>();
        foreach (var item in best)
        {
            if (item.Interior is not { } middle || Similarity(middle, item.Vector) < .55 ||
                !Prefers(item.Vector, .40, .08) || !Prefers(middle, .43, .10) ||
                kept.Any(previous => Math.Max(previous.Turn.StartSample - item.Turn.EndSample,
                    item.Turn.StartSample - previous.Turn.EndSample) < 3 * RATE))
            {
                continue;
            }
            kept.Add(item);
        }
        return kept.Count >= 2 && kept.Any(item => search.Score(item.Vector, role) >= .58)
            ? Center(kept.Select(item => item.Interior!).ToArray()) : null;

        bool Prefers(float[] vector, double minimum, double margin)
        {
            var ranked = search.TopTwo(vector);
            return ranked.Length > 0 && ranked[0].RoleId == role && ranked[0].Score >= minimum &&
                (ranked.Length == 1 || ranked[0].Score - ranked[1].Score >= margin);
        }
    }

    internal static IEnumerable<List<T>> CompleteLink<T>(T[] pool, double threshold, Func<T, T, double> compare)
    {
        // Dissimilarity of merged clusters is the worse of the two. Never merge simultaneous voices.
        var groups = pool.Select(item => new List<T> { item }).ToArray();
        var scores = new double[groups.Length, groups.Length];
        var pairs = new PriorityQueue<(int A, int B), double>();
        for (var i = 0; i < groups.Length; i++)
        {
            for (var j = i + 1; j < groups.Length; j++)
            {
                Put(i, j, compare(pool[i], pool[j]));
            }
        }
        while (pairs.TryDequeue(out var pair, out var cost))
        {
            var (a, b) = pair;
            if (groups[a].Count == 0 || groups[b].Count == 0 || -cost != scores[a, b])
            {
                continue;
            }
            groups[a].AddRange(groups[b]);
            groups[b].Clear();
            for (var other = 0; other < groups.Length; other++)
            {
                if (other != a && groups[other].Count != 0)
                {
                    Put(a, other, Math.Min(scores[a, other], scores[b, other]));
                }
            }
        }
        return groups.Where(g => g.Count > 0);

        void Put(int i, int j, double similarity)
        {
            scores[i, j] = scores[j, i] = similarity;
            if (similarity >= threshold)
            {
                pairs.Enqueue((i, j), -similarity);
            }
        }
    }
}
