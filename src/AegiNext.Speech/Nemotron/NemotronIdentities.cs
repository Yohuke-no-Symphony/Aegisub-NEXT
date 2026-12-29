namespace AegiNext.Speech;

internal sealed record NemotronIdentity(Guid? Role = null, Guid? Suggestion = null, int? Group = null,
    bool Conflict = false, int Support = 0);

// Each independent solo probe votes once, even if five subtitles use the same probe.
internal sealed class NemotronIdentities
{
    private const int RATE = NemotronPlan.RATE;
    private const int MAX_SEEDS = 1024;
    private readonly IReadOnlyList<SpeakerCamObservation> observations;
    private readonly NemotronIdentity[] labels;
    private readonly HashSet<int> directVotes = [];
    private readonly SpeakerRecognitionPolicy policy;
    private readonly NemotronPlan timeline;
    private readonly Dictionary<int, int> modes = [];
    internal SpeakerVectorSearch Search { get; }
    internal int? Mode(int probe) => modes.TryGetValue(probe, out var key) ? key : null;
    internal bool IsDirect(int probe) => directVotes.Contains(probe);
    private readonly List<Anchor> anchors = [];
    private sealed record Anchor(int Key, Guid? Role, float[] Center, int Count);

    internal NemotronIdentities(NemotronPlan plan, IReadOnlyList<SpeakerCamObservation> observations,
        SpeakerVoiceIndex library, CancellationToken token)
    {
        timeline = plan;
        Search = library.Search;
        this.observations = observations;
        policy = library.Policy;
        labels = new NemotronIdentity[observations.Count];
        for (var i = 0; i < labels.Length; i++)
        {
            var local = observations[i];
            var first = local.Matches.FirstOrDefault();
            var conflict = first is not null && first.Score >= policy.Suggestion && local.Matches.Length > 1 &&
                first.Score - local.Matches[1].Score < SpeakerRecognitionPolicy.ROLE_MARGIN;
            labels[i] = new(Suggestion: !conflict && first?.Score >= policy.Suggestion ? first.RoleId : null,
                Conflict: conflict);
        }

        var samples = plan.Parts.Where(x => x.Probe >= 0 && x.Length >= RATE &&
            observations[x.Probe].Vector is not null && !labels[x.Probe].Conflict).ToArray();
        // A gap outside all timing candidates cannot establish that a registered speaker is present.
        var cues = plan.Cues.OrderBy(c => c.StartSample).ToArray();
        var localWinners = new Dictionary<int, Guid>();
        var cursor = 0;
        foreach (var part in samples)
        {
            while (cursor < cues.Length && cues[cursor].EndSample <= part.Start)
            {
                cursor++;
            }
            if (cursor < cues.Length && cues[cursor].StartSample < part.End &&
                observations[part.Probe].Winner(policy) is { } winner)
            {
                localWinners[part.Probe] = winner.RoleId;
            }
        }
        foreach (var role in localWinners.GroupBy(v => v.Value))
        {
            var votes = role.Select(v => v.Key).ToArray();
            if (votes.Length < 2 || votes.Sum(i => plan.Windows[i].EndSample - plan.Windows[i].StartSample) <
                SpeakerRecognitionPolicy.MINIMUM_EVIDENCE)
            {
                continue;
            }
            foreach (var i in votes)
            {
                labels[i] = new(role.Key, Support: votes.Length);
                directVotes.Add(i);
            }
        }

        // Bound the quadratic table for long recordings. Remaining observations
        // can attach later but never move a center or start a chain of merges.
        var seed = samples.Length <= MAX_SEEDS ? samples : Enumerable.Range(0, MAX_SEEDS)
            .Select(i => samples[(int)((long)i * (samples.Length - 1) / (MAX_SEEDS - 1))]).ToArray();
        foreach (var cluster in Cluster(seed, token))
        {
            var members = cluster.Select(i => seed[i]).ToArray();
            if (members.Length == 1 && members[0].Length < 3 * RATE)
            {
                continue;
            }
            var known = members.Where(x => labels[x.Probe].Role.HasValue).ToArray();
            // A handful of weak name suggestions must not swallow a cluster of
            // unknown voices. Use just the independent references for its center.
            var anonymous = members.Where(x => !labels[x.Probe].Role.HasValue &&
                !labels[x.Probe].Suggestion.HasValue).ToArray();
            var named = known.Length > 0 && known.Length * 4 >= members.Length;
            var references = named ? known : anonymous;
            if (references.Length == 0 || !named && references.Length == 1 && references[0].Length < 3 * RATE)
            {
                continue;
            }
            var center = SpeakerTurnWindows.Center(references.Select(m => observations[m.Probe].Vector!).ToArray());
            if (center is null)
            {
                continue;
            }
            var role = named ? labels[known[0].Probe].Role : null;
            var key = references.Min(m => m.Probe);
            var anchor = new Anchor(key, role, center, references.Length);
            anchors.Add(anchor);
            foreach (var member in members)
            {
                var i = member.Probe;
                modes[i] = key;
                if (labels[i].Role.HasValue)
                {
                    continue;
                }
                if (role is null)
                {
                    if (!labels[i].Suggestion.HasValue)
                    {
                        labels[i] = new(Group: key, Support: references.Length);
                    }
                }
                else if (known.Length >= 2)
                {
                    Attach(i, anchor, Similarity(observations[i].Vector, center));
                }
            }
        }
        foreach (var part in plan.Parts.Where(x => x.Probe >= 0))
        {
            token.ThrowIfCancellationRequested();
            var i = part.Probe;
            var label = labels[i];
            if (label.Role.HasValue || label.Group.HasValue || label.Conflict || observations[i].Vector is not { } vector)
            {
                continue;
            }
            var best = anchors.Select(a => (Anchor: a, Score: Similarity(vector, a.Center)))
                .OrderByDescending(x => x.Score).Take(2).ToArray();
            if (best.Length > 0 && best[0].Score >= .55 &&
                (best.Length == 1 || best[0].Score - best[1].Score >= .08))
            {
                var selected = best[0].Anchor;
                // A short reply excluded from the seed set must obey the
                // same simultaneous-speech constraint as its longer peers.
                var blocked = timeline.Intersect(part.Start - 4L * RATE, part.End + 4L * RATE)
                    .Any(other => other.Probe >= 0 && (selected.Role.HasValue
                        ? Label(other.Probe).Role == selected.Role : Label(other.Probe).Group == selected.Key) &&
                        Separated(part, other));
                if (!blocked)
                {
                    modes[i] = selected.Key;
                    Attach(i, selected, best[0].Score);
                }
            }
        }
    }

    internal bool Different(int left, int right)
    {
        var x = Label(left);
        var y = Label(right);
        return x.Role.HasValue && y.Role.HasValue && x.Role != y.Role ||
            x.Group.HasValue && y.Group.HasValue && x.Group != y.Group ||
            x.Role.HasValue && y.Group.HasValue || y.Role.HasValue && x.Group.HasValue;
    }

    internal NemotronIdentity Label(int probe) => probe < 0 ? new() : labels[probe];
    internal SpeakerCamObservation Observation(int probe) => probe < 0 ? new(null, []) : observations[probe];

    // Track IDs are a local prior, never a file-wide name. Compare against
    // independent solo probes in the nearby scene, including negative evidence.
    internal NemotronIdentity Context(NemotronInterval current)
    {
        var own = Label(current.Probe);
        if (own.Conflict || !current.Solo)
        {
            return own;
        }
        var nearby = timeline.Intersect(current.Start - 90L * RATE, current.End + 90L * RATE)
            .Where(p => p.Mask == current.Mask && p.Probe >= 0 && p.Probe != current.Probe &&
                p.Length >= RATE && observations[p.Probe].Vector is not null)
            .OrderBy(p => Math.Abs(p.Start - current.Start)).Take(10).ToArray();
        if (nearby.Length < 3)
        {
            return own;
        }
        // Only independent direct matches may vote. A name inherited from
        // a cluster or a neighbouring probe must never reinforce itself.
        var direct = nearby.Where(p => directVotes.Contains(p.Probe)).Select(p => Label(p.Probe).Role)
            .OfType<Guid>().ToArray();
        var winner = direct.GroupBy(role => role).OrderByDescending(group => group.Count()).FirstOrDefault();
        int Supports(Guid roleId) => nearby.Count(p => !Label(p.Probe).Conflict &&
            Observation(p.Probe).Matches.FirstOrDefault() is { } match &&
            match.RoleId == roleId && match.Score >= policy.Suggestion);
        var reliable = winner is not null && winner.Count() >= 2 && Supports(winner.Key) * 3 >= nearby.Length * 2;
        if (own.Role is { } known)
        {
            if (reliable && winner!.Key != known)
            {
                return new(Conflict: true);
            }
            var support = Supports(known);
            if (nearby.Length >= 4 && (support * 2 < nearby.Length && direct.Count(x => x == known) < 2 ||
                direct.All(x => x != known) && Observation(current.Probe).Winner(policy) is null))
            {
                return new(Suggestion: known);
            }
            return own;
        }
        if (!reliable)
        {
            if (!own.Group.HasValue && !own.Suggestion.HasValue && current.Length < RATE)
            {
                var group = nearby.Select(p => Label(p.Probe).Group).OfType<int>()
                    .GroupBy(i => i).OrderByDescending(g => g.Count()).FirstOrDefault();
                if (group is not null && group.Count() * 4 >= 3 * nearby.Length &&
                    nearby.Any(p => Label(p.Probe).Group == group.Key &&
                        Math.Max(p.Start - current.End, current.Start - p.End) <= 2 * RATE) &&
                    (current.Probe < 0 || Similarity(Observation(current.Probe).Vector,
                        anchors.First(a => a.Key == group.Key).Center) >= .35))
                {
                    return new(Group: group.Key, Support: group.Count());
                }
            }
            return own;
        }
        var role = winner!.Key;
        var local = Observation(current.Probe).Matches;
        if (own.Suggestion is { } suggested && suggested != role)
        {
            return new(Conflict: true);
        }
        if (local.FirstOrDefault() is { } match)
        {
            if (match.RoleId != role || match.Score < .38 ||
                local.Length > 1 && match.Score - local[1].Score < SpeakerRecognitionPolicy.ROLE_MARGIN)
            {
                return own;
            }
            if (match.Score >= .48 && winner.Count() >= 3 && (!own.Group.HasValue || match.Score >= .55))
            {
                return new(role, Support: winner.Count());
            }
        }
        return new(Suggestion: role, Support: winner.Count());
    }

    private void Attach(int i, Anchor anchor, double score)
    {
        if (anchor.Role is not { } id)
        {
            if (labels[i].Suggestion is null)
            {
                labels[i] = new(Group: anchor.Key, Support: anchor.Count);
            }
            return;
        }
        if (labels[i].Suggestion is { } other && other != id)
        {
            labels[i] = new(Conflict: true);
            return;
        }
        if (score >= .60 && labels[i].Suggestion == id && observations[i].Matches[0].SupportingSamples > 0)
        {
            labels[i] = new(id, Support: anchor.Count);
        }
        else if (score >= .55 && observations[i].Matches.FirstOrDefault()?.RoleId == id)
        {
            labels[i] = new(Suggestion: id, Support: anchor.Count);
        }
    }

    private static double Similarity(float[]? a, float[]? b) => SpeakerAcousticProfile.Similarity(a, b);

    internal bool Separated(NemotronInterval a, NemotronInterval b)
    {
        if (a.Mask == b.Mask)
        {
            return false;
        }
        if (a.Start > b.Start)
        {
            (a, b) = (b, a);
        }
        return b.Start - a.End <= 4 * RATE && timeline.Intersect(a.End, b.Start)
            .Any(p => p.Length >= RATE / 4 && (p.Mask & a.Mask) != 0 && (p.Mask & b.Mask) != 0);
    }

    // Average linkage on cosine similarity. A sustained two-track transition
    // separates the adjacent solo references even after other clusters merge.
    private IEnumerable<List<int>> Cluster(NemotronInterval[] seed, CancellationToken token)
    {
        const double threshold = .48;
        var n = seed.Length;
        var scores = new double[n, n];
        var groups = Enumerable.Range(0, n).Select(i => new List<int> { i }).ToArray();
        // Only verified roles constrain merges. Competing weak guesses
        // remain evidence for review and must not partition anonymous voices.
        var roles = seed.Select(s => labels[s.Probe].Role).ToArray();
        var queue = new PriorityQueue<(int A, int B, int Na, int Nb), (double, int, int)>();
        void Update(int i, int j, double value)
        {
            scores[i, j] = scores[j, i] = value;
            if (value >= threshold)
            {
                queue.Enqueue((i, j, groups[i].Count, groups[j].Count), (-value, i, j));
            }
        }
        for (var i = 0; i < n; i++)
        {
            token.ThrowIfCancellationRequested();
            for (var j = i + 1; j < n; j++)
            {
                var a = seed[i];
                var b = seed[j];
                var exclude = Separated(a, b);
                Update(i, j, exclude ? double.NegativeInfinity : Similarity(observations[a.Probe].Vector, observations[b.Probe].Vector));
            }
        }
        while (queue.TryDequeue(out var item, out _))
        {
            token.ThrowIfCancellationRequested();
            var (a, b, na, nb) = item;
            if (groups[a].Count != na || groups[b].Count != nb ||
                roles[a].HasValue && roles[b].HasValue && roles[a] != roles[b])
            {
                continue;
            }
            groups[a].AddRange(groups[b]);
            groups[b].Clear();
            roles[a] ??= roles[b];
            for (var i = 0; i < n; i++)
            {
                if (i != a && groups[i].Count > 0)
                {
                    Update(a, i, (scores[a, i] * na + scores[b, i] * nb) / (na + nb));
                }
            }
        }
        return groups.Where(g => g.Count > 0);
    }
}
