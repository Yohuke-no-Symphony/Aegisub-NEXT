namespace AegiNext.Speech;

// One vote per independent solo window. Only the original enrolments feed the
// scores, never last round's proposals. Neighbour information travels one hop.
internal sealed class NemotronRoleVotes
{
    private const int NEIGHBORS = 5;
    private const long RANGE = 90L * NemotronPlan.RATE;
    private readonly Dictionary<int, Guid> votes = [];

    internal Guid? For(int probe) => votes.TryGetValue(probe, out var role) ? role : null;

    internal NemotronRoleVotes(NemotronInterval[] samples, NemotronIdentities ids, CancellationToken token)
    {
        var roles = ids.Search.Roles.Order().ToArray();
        if (roles.Length == 0 || samples.Length == 0)
        {
            return;
        }
        var neighbors = new List<(int Index, double Score)>[samples.Length];
        var main = new double[samples.Length, roles.Length];
        var modes = new double[samples.Length, roles.Length];
        for (var i = 0; i < samples.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var current = samples[i];
            var vector = ids.Observation(current.Probe).Vector!;
            neighbors[i] = new(NEIGHBORS + 1);
            for (var r = 0; r < roles.Length; r++)
            {
                main[i, r] = ids.Search.CenterScore(vector, roles[r]);
                modes[i, r] = ids.Search.ModeScore(vector, roles[r]);
            }
            for (var j = i - 1; j >= 0 && current.Start - samples[j].Start <= RANGE; j--)
            {
                var other = samples[j];
                var similarity = SpeakerAcousticProfile.Similarity(vector, ids.Observation(other.Probe).Vector);
                if (similarity < .55 || ids.Separated(other, current) ||
                    ids.Label(current.Probe).Role is { } a && ids.Label(other.Probe).Role is { } b && a != b)
                {
                    continue;
                }
                Add(neighbors[i], j, similarity);
                Add(neighbors[j], i, similarity);
            }
        }
        for (var i = 0; i < samples.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var mutual = neighbors[i].Where(n => neighbors[n.Index].Any(m => m.Index == i)).ToArray();
            double Score(double[,] values, int r)
            {
                if (mutual.Length == 0)
                {
                    return values[i, r];
                }
                var sum = 0d;
                foreach (var neighbor in mutual)
                {
                    sum += values[neighbor.Index, r];
                }
                return (values[i, r] + sum / mutual.Length) / 2;
            }
            var best = -1;
            var first = double.NegativeInfinity;
            var second = double.NegativeInfinity;
            var reviewed = -1;
            var strongest = double.NegativeInfinity;
            for (var r = 0; r < roles.Length; r++)
            {
                var score = Score(main, r);
                if (score > first)
                {
                    second = first;
                    first = score;
                    best = r;
                }
                else
                {
                    second = Math.Max(second, score);
                }
                var check = Score(modes, r);
                if (check > strongest)
                {
                    strongest = check;
                    reviewed = r;
                }
            }
            var probe = samples[i].Probe;
            if (best >= 0 && best == reviewed && first >= .55 && first - second >= .08 &&
                (roles.Length > 1 || strongest >= .55) &&
                (ids.Label(probe).Role is not { } role || role == roles[best]))
            {
                votes.Add(probe, roles[best]);
            }
        }
    }

    private static void Add(List<(int Index, double Score)> list, int index, double score)
    {
        var position = list.FindIndex(x => score > x.Score || score == x.Score && index < x.Index);
        list.Insert(position < 0 ? list.Count : position, (index, score));
        if (list.Count > NEIGHBORS)
        {
            list.RemoveAt(NEIGHBORS);
        }
    }

    internal (Guid? Role, bool Mixed) Assess(IReadOnlyList<NemotronInterval> samples)
    {
        var counts = samples.Select(p => For(p.Probe)).OfType<Guid>()
            .GroupBy(id => id).OrderByDescending(g => g.Count()).ToArray();
        var valid = counts.Sum(g => g.Count());
        var mixed = counts.Length > 1 && counts[1].Count() >= 3 && counts[1].Count() * 5 >= valid;
        if (valid < 3 || valid * 4 < samples.Count || counts[0].Count() * 10 < valid * 9)
        {
            return (null, mixed);
        }
        return (counts[0].Key, false);
    }
}
