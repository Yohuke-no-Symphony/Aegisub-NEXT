using static AegiNext.Speech.SpeakerAcousticProfile;
using static AegiNext.Speech.NemotronWeightedKMeans;

namespace AegiNext.Speech;

// Run after the ordinary joint resolver. A total is a prior on identities,
// independent of the number of tracks and of the number of acoustic modes.
internal sealed partial class NemotronSpeakerPrior(NemotronPlan plan, NemotronIdentities ids)
{
    private const int RATE = NemotronPlan.RATE;
    private sealed record Seed(int Person, Guid? Role, int[] Probes, float[] Mean);
    private sealed record Mode(int Index, float[] Center, int Support);
    private sealed record Person(int Index, Guid? Role, Mode[] Modes);

    private float[] Vector(int probe) => ids.Observation(probe).Vector!;

    internal void Apply(int expected, AnalyzedSpeaker[] speakers, SpeakerAnalysisTurn[] turns, CancellationToken token)
    {
        finalRoster = null;
        if (expected < 1)
        {
            return;
        }
        token.ThrowIfCancellationRequested();
        var parts = plan.Parts.Where(p => p.Solo && p.Probe >= 0 && ids.Observation(p.Probe).Vector is not null)
            .ToDictionary(p => p.Probe);
        var clean = turns.Where(t => !t.IsOverlap && t.TimingReason is "joint" or "joint_split" &&
            t.ReviewReason is null or "speaker_identity_uncertain" && parts.ContainsKey(t.VoiceProbe)).ToArray();
        var seeds = new List<Seed>();
        var sources = new Dictionary<int, int>();
        foreach (var group in clean.Where(t => !speakers[t.Index].IsAttached &&
                     speakers[t.Index].IdentityIndex.HasValue && parts[t.VoiceProbe].Length >= RATE)
                     .GroupBy(t => speakers[t.Index].IdentityIndex!.Value))
        {
            token.ThrowIfCancellationRequested();
            var probes = group.Select(t => t.VoiceProbe).Where(p => sources.TryAdd(p, group.Key)).ToArray();
            if (probes.Length > 0)
            {
                seeds.Add(new(group.Key, speakers[group.First().Index].RoleId, probes, Mean(probes.Select(Vector))));
            }
        }
        if (seeds.Count == 0)
        {
            return;
        }

        var known = speakers.Select(s => s.RoleId).OfType<Guid>().Distinct().Count();
        var blocked = Exclusions(turns, speakers, parts, sources, token);
        var deferred = new HashSet<int>();
        var owners = Assign(seeds, expected - known, blocked, deferred, token);
        var models = new List<Person>();
        var byPerson = turns.Where(t => speakers[t.Index].IdentityIndex is { } id && owners.ContainsKey(id))
            .GroupBy(t => owners[speakers[t.Index].IdentityIndex!.Value]).ToDictionary(g => g.Key, g => g.ToArray());
        foreach (var group in seeds.GroupBy(s => owners[s.Person]))
        {
            token.ThrowIfCancellationRequested();
            var samples = group.SelectMany(s => s.Probes).ToArray();
            // A cluster that failed the roster check may veto a close match.
            // Do not expand it or break it into more review groups.
            if (deferred.Contains(group.Key))
            {
                var rival = SpeakerTurnWindows.Center(samples.Select(Vector).ToArray());
                if (rival is not null)
                {
                    models.Add(new(group.Key, null, [new(group.Key, rival, samples.Length)]));
                }
                continue;
            }
            var modes = FitModes(samples, byPerson[group.Key], group.Key, speakers, token);
            if (modes.Length > 0)
            {
                models.Add(new(group.Key, group.First().Role, modes));
            }
        }

        finalRoster = new(expected, models.ToArray(), deferred,
            sources.ToDictionary(x => x.Key, x => owners[x.Value]),
            blocked.Select(x => (owners.GetValueOrDefault(x.Item1, x.Item1),
                                 owners.GetValueOrDefault(x.Item2, x.Item2))).ToHashSet());

        // All decisions use the frozen centers. A suggestion is never fed back
        // into the model and cannot make a row eligible for automatic application.
        foreach (var t in clean)
        {
            token.ThrowIfCancellationRequested();
            var i = t.Index;
            if (t.ReviewReason != "speaker_identity_uncertain" || speakers[i].IdentityIndex.HasValue ||
                sources.ContainsKey(t.VoiceProbe))
            {
                continue;
            }
            var vector = Vector(t.VoiceProbe);
            var top = models.Select(person =>
            {
                var mode = person.Modes.MaxBy(m => Similarity(m.Center, vector))!;
                return (Person: person, Mode: mode, Score: Similarity(mode.Center, vector));
            }).OrderByDescending(x => x.Score).Take(2).ToArray();
            if (top.Length == 0 || deferred.Contains(top[0].Person.Index) || top[0].Score < .55 ||
                top[0].Mode.Support < 2 ||
                top.Length > 1 && top[0].Score - top[1].Score < .08)
            {
                continue;
            }
            var (candidate, best, _) = top[0];
            var part = parts[t.VoiceProbe];
            if (plan.Intersect(part.Start - 4L * RATE, part.End + 4L * RATE)
                .Any(p => sources.TryGetValue(p.Probe, out var peer) && owners[peer] == candidate.Index &&
                    ids.Separated(p, part)))
            {
                continue;
            }
            if (candidate.Role is { } role)
            {
                if (!t.SuggestedSpeakerId.HasValue)
                {
                    speakers[i] = speakers[i] with { SuggestedSpeakerId = role };
                    turns[i] = t with { SuggestedSpeakerId = role };
                }
            }
            else
            {
                speakers[i] = speakers[i] with
                {
                    IdentityIndex = candidate.Index, CenterIndex = best.Index,
                    IdentitySource = "anonymous", IsAttached = true
                };
            }
        }
    }

    private HashSet<(int, int)> Exclusions(SpeakerAnalysisTurn[] turns, AnalyzedSpeaker[] speakers,
        Dictionary<int, NemotronInterval> parts, Dictionary<int, int> sources, CancellationToken token)
    {
        var blocked = new HashSet<(int, int)>();
        void Block(int a, int b)
        {
            if (a != b)
            {
                blocked.Add((a, b));
                blocked.Add((b, a));
            }
        }

        // Never undo a supported scene split from the first pass.
        var original = new Dictionary<int, int>();
        foreach (var (probe, person) in sources)
        {
            token.ThrowIfCancellationRequested();
            if (ids.Label(probe).Group is { } source && !original.TryAdd(source, person))
            {
                Block(original[source], person);
            }
            var part = parts[probe];
            foreach (var other in plan.Intersect(part.Start - 4L * RATE, part.Start))
            {
                if (sources.TryGetValue(other.Probe, out var peer) && ids.Separated(other, part))
                {
                    Block(peer, person);
                }
            }
        }

        // Include nested subtitle turns even if their reference probes are
        // entirely outside the intersection. Resolver output is time ordered.
        for (var i = 0; i < turns.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            if (speakers[i].IdentityIndex is not { } a)
            {
                continue;
            }
            for (var j = i + 1; j < turns.Length && turns[j].StartSample < turns[i].EndSample; j++)
            {
                if (speakers[j].IdentityIndex is { } b)
                {
                    Block(a, b);
                }
            }
        }
        return blocked;
    }

    private static Dictionary<int, int> Assign(List<Seed> seeds, int remaining, HashSet<(int, int)> blocked,
        HashSet<int> deferred, CancellationToken token)
    {
        var owners = seeds.ToDictionary(s => s.Person, s => s.Person);
        var unknown = seeds.Where(s => !s.Role.HasValue).ToArray();
        if (remaining >= unknown.Length)
        {
            return owners;
        }
        deferred.UnionWith(unknown.Select(s => s.Person));
        if (remaining <= 0)
        {
            return owners;
        }

        // Keep single probes independent. If a main identity may still be
        // missing, reserve the smaller groups rather than spending the last
        // available place on a second acoustic mode of a frequent speaker.
        var substantial = unknown.Count(s => s.Probes.Length >= MainSupport);
        var reserve = substantial > 0 && substantial < remaining;
        unknown = unknown.Where(s => s.Probes.Length >= (reserve ? MainSupport : 2)).ToArray();
        if (unknown.Length <= remaining)
        {
            deferred.ExceptWith(unknown.Select(s => s.Person));
            return owners;
        }

        var partition = Fit(unknown.Select(s => new Point(s.Mean, s.Probes.Length)).ToArray(), remaining, token);
        foreach (var group in unknown.Index().GroupBy(x => partition[x.Index]))
        {
            token.ThrowIfCancellationRequested();
            var ordered = group.Select(x => x.Item).OrderByDescending(s => s.Probes.Length).ToArray();
            var anchor = ordered[0];
            var reference = (float[])anchor.Mean.Clone();
            if (!Normalize(reference))
            {
                continue;
            }
            deferred.Remove(anchor.Person);
            var accepted = new List<int> { anchor.Person };
            foreach (var seed in ordered.Skip(1))
            {
                var center = (float[])seed.Mean.Clone();
                if (Normalize(center) && Similarity(center, reference) >= .55 &&
                    !accepted.Any(other => blocked.Contains((other, seed.Person))))
                {
                    deferred.Remove(seed.Person);
                    accepted.Add(seed.Person);
                    owners[seed.Person] = anchor.Person;
                }
            }
        }
        return owners;
    }

    private Mode[] FitModes(int[] probes, SpeakerAnalysisTurn[] rows, int person,
        AnalyzedSpeaker[] speakers, CancellationToken token)
    {
        var assignment = probes.Length >= 6
            ? Fit(probes.Select(i => new Point(Vector(i))).ToArray(), 2, token) : new int[probes.Length];
        if (assignment.Count(i => i == 0) < 3 || assignment.Count(i => i == 1) < 3)
        {
            Array.Clear(assignment);
        }
        var modes = new List<Mode>();
        var membership = new Dictionary<int, int>();
        foreach (var group in probes.Index().GroupBy(x => assignment[x.Index]))
        {
            var samples = group.Select(x => x.Item).ToHashSet();
            var center = SpeakerTurnWindows.Center(samples.Select(Vector).ToArray());
            if (center is null)
            {
                continue;
            }
            var key = rows.First(t => samples.Contains(t.VoiceProbe)).Index;
            modes.Add(new(key, center, samples.Count));
            foreach (var probe in samples)
            {
                membership.Add(probe, key);
            }
        }
        if (modes.Count == 0)
        {
            return [];
        }
        // Rows without an independent vector follow their original group's
        // main mode. They neither create nor shift an acoustic center.
        var fallback = rows.Where(t => membership.ContainsKey(t.VoiceProbe))
            .GroupBy(t => speakers[t.Index].IdentityIndex!.Value)
            .ToDictionary(g => g.Key, g => g.DistinctBy(t => t.VoiceProbe)
                .GroupBy(t => membership[t.VoiceProbe]).MaxBy(m => m.Count())!.Key);
        foreach (var row in rows)
        {
            var i = row.Index;
            var old = speakers[i];
            if (!membership.TryGetValue(row.VoiceProbe, out var mode))
            {
                mode = ids.Observation(row.VoiceProbe).Vector is { } v
                    ? modes.MaxBy(m => Similarity(m.Center, v))!.Index
                    : fallback.GetValueOrDefault(old.IdentityIndex!.Value, modes[0].Index);
            }
            speakers[i] = old with { IdentityIndex = person, CenterIndex = mode };
        }
        return modes.ToArray();
    }
}
