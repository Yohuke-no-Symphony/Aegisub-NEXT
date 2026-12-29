using System.Numerics;
using AegiNext.Koumori;

namespace AegiNext.Speech;

public sealed record NemotronReference(Guid? Role, int? Group, string? AudioPath,
    KoumoriAnalysisRange[] Clips, float[] Center)
{
    internal int? Mode { get; init; }
    internal (Guid? Role, int? Group) Person => (Role, Group);

    internal bool Matches(AnalyzedSpeaker speaker) => Role.HasValue
        ? Role == speaker.RoleId : Group.HasValue && Group == speaker.IdentityIndex && speaker.RoleId is null;

    public float[] Read(ISpeakerAudioSource source) => AudioPath is { } path
        ? new SpeakerVoiceReference(Role!.Value, "", path).ReadAudio()
        : Clips.SelectMany(c => source.Read(c.StartSample, checked((int)(c.EndSample - c.StartSample)))).ToArray();
}

public sealed record NemotronWindow(long Start, long End, int[] Turns, int[] References, int Known,
    int? Target, double Activity, bool Contextual = false);
public sealed record NemotronScores(float[] Sond, double[] Cam);
public sealed record NemotronCandidate(Guid? Role, int? Group, double Sond, double Cam);
public sealed record NemotronEvidence(long Start, long End, double Activity, int Known, bool UniqueTarget,
    NemotronCandidate[] Candidates, bool Contextual = false);

// Each job covers only the intersection. The source turns are never cropped,
// even if a turn participates in several different combinations of speakers.
public sealed record NemotronMixturePlan(NemotronReference[] Voices, NemotronWindow[] Windows)
{
    public const int LIMIT = 5;
    private const int RATE = NemotronPlan.RATE;
    private const int MIN = SpeakerTimingAlignment.MINIMUM_SAMPLES;

    internal static NemotronMixturePlan Create(NemotronPlan plan, NemotronIdentities identities,
        SpeakerVoiceIndex library, AnalyzedSpeaker[] speakers, SpeakerAnalysisTurn[] turns, CancellationToken token,
        bool useAnonymousModes = false)
    {
        var clean = turns.Where(t => !t.IsOverlap && t.TimingReason is "joint" or "joint_split" &&
            speakers[t.Index].IdentityIndex.HasValue && t.ReviewReason is null or "speaker_identity_uncertain").ToArray();
        var voices = References(plan, identities, library, speakers, clean, token, useAnonymousModes);
        var windows = new List<NemotronWindow>();
        foreach (var (a, b, active) in Intersections(plan, turns))
        {
            token.ThrowIfCancellationRequested();
            var unresolved = active.Where(i => !speakers[i].IdentityIndex.HasValue).ToArray();
            if (unresolved.Length == 0 || active.Length > LIMIT)
            {
                continue;
            }
            // Never assign an unordered set of predicted speakers to coincident
            // lines. There must be exactly one unaccounted-for line and no
            // unseen acoustic track for a suggestion to have a unique owner.
            var confirmed = active.Except(unresolved).ToArray();
            var expected = Math.Max(2, active.Length);
            var parts = plan.Intersect(a, b).ToArray();
            var supported = parts.Where(x => BitOperations.PopCount((uint)x.Mask) == expected && x.Inside(a, b) >= MIN)
                .Sum(x => x.Inside(a, b)) / (double)(b - a);
            var extra = parts.Any(x => BitOperations.PopCount((uint)x.Mask) > expected);
            int? target = unresolved.Length == 1 && active.Length >= 2 && !extra &&
                turns[unresolved[0]].ReviewReason == "speaker_overlap" ? unresolved[0] : null;

            // When no cue owns a reliable identity, look for a continuing
            // local track supported by independent probes on both sides.
            // This can narrow the ranking but cannot identify a subtitle.
            var context = confirmed.Length == 0 && expected == 2 && supported >= .5 && !extra && voices.Length > 1
                ? ContinuingVoice(plan, identities, voices, a, b) : null;
            var nearby = clean.Where(t => t.EndSample >= a - 90L * RATE && t.StartSample <= b + 90L * RATE).ToArray();
            var eligible = voices.Index().Where(x => !x.Item.Clips.Any(c => c.StartSample < b && c.EndSample > a))
                .Select(x => (x.Index, Voice: x.Item,
                    Known: context == x.Index || confirmed.Any(i => x.Item.Matches(speakers[i])),
                    Suggested: x.Item.Role.HasValue && unresolved.Any(i => turns[i].SuggestedSpeakerId == x.Item.Role),
                    Distance: nearby.Where(t => x.Item.Matches(speakers[t.Index]) &&
                            (!x.Item.Mode.HasValue || x.Item.Mode == speakers[t.Index].CenterIndex))
                        .Select(t => Math.Max(a - t.EndSample, t.StartSample - b)).DefaultIfEmpty(long.MaxValue).Min()))
                .Where(x => x.Known || x.Voice.Role.HasValue || x.Distance != long.MaxValue)
                .OrderByDescending(x => x.Known).ThenByDescending(x => x.Suggested).ThenBy(x => x.Distance)
                .DistinctBy(x => x.Voice.Person).Take(LIMIT).ToArray();
            var known = eligible.Count(x => x.Known);
            if (eligible.Length == known)
            {
                continue;
            }
            if (known != confirmed.Length)
            {
                target = null;
            }
            windows.Add(new(a, b, active, eligible.Select(x => x.Index).ToArray(), known, target, supported, context.HasValue));
        }
        return new(voices, windows.ToArray());
    }

    private static int? ContinuingVoice(NemotronPlan plan, NemotronIdentities identities,
        NemotronReference[] voices, long start, long end)
    {
        var around = plan.Intersect(start - 6 * RATE, end + 6 * RATE)
            .Where(p => p.Solo && p.Probe >= 0 && p.Length >= RATE / 2).ToArray();
        var left = around.LastOrDefault(p => p.End <= start);
        var right = around.FirstOrDefault(p => p.Start >= end);
        if (left is null || right is null || left.Mask != right.Mask ||
            start - left.End > RATE || right.Start - end > RATE ||
            plan.Intersect(left.End, right.Start).Any(p => (p.Mask & left.Mask) == 0) ||
            identities.Different(left.Probe, right.Probe))
        {
            return null;
        }
        int? Match(int probe)
        {
            var vector = identities.Observation(probe).Vector;
            var ordered = voices.Index().Select(x => (x.Index,
                Score: SpeakerAcousticProfile.Similarity(vector, x.Item.Center)))
                .OrderByDescending(x => x.Score).DistinctBy(x => voices[x.Index].Person).Take(2).ToArray();
            return ordered.Length >= 2 && ordered[0].Score >= .55 &&
                ordered[0].Score - ordered[1].Score >= .08 ? ordered[0].Index : null;
        }
        var anchor = Match(left.Probe);
        return anchor is { } a && Match(right.Probe) is { } b && voices[a].Person == voices[b].Person
            ? anchor : null;
    }

    internal static IEnumerable<(long Start, long End, int[] Turns)> Intersections(
        NemotronPlan plan, SpeakerAnalysisTurn[] turns)
    {
        var active = new SortedSet<int>();
        var edges = turns.Where(t => t.IsOverlap).SelectMany(t => new[]
        {
            (At: t.StartSample, t.Index, Start: true), (At: t.EndSample, t.Index, Start: false)
        }).OrderBy(x => x.At).ThenBy(x => x.Start);
        long last = 0;
        foreach (var edge in edges)
        {
            if (active.Count > 0 && edge.At - last >= MIN)
            {
                var owners = active.ToArray();
                var simultaneous = plan.Intersect(last, edge.At)
                    .Where(p => BitOperations.PopCount((uint)p.Mask) > 1 && p.Inside(last, edge.At) >= MIN)
                    .ToArray();
                if (simultaneous.Length == 0 && active.Count > 1)
                {
                    // Timing-only intersection. Retain it for inspection, but
                    // never promote its scores without a sustained second track.
                    foreach (var range in Split(last, edge.At, owners))
                    {
                        yield return range;
                    }
                }
                foreach (var part in simultaneous)
                {
                    foreach (var range in Split(Math.Max(last, part.Start), Math.Min(edge.At, part.End), owners))
                    {
                        yield return range;
                    }
                }
            }
            if (edge.Start)
            {
                active.Add(edge.Index);
            }
            else
            {
                active.Remove(edge.Index);
            }
            last = edge.At;
        }

        static IEnumerable<(long, long, int[])> Split(long a, long b, int[] owners)
        {
            var count = (b - a + 16 * RATE - 1) / (16 * RATE);
            for (long i = 0; i < count; i++)
            {
                yield return (a + i * (b - a) / count, a + (i + 1) * (b - a) / count, owners);
            }
        }
    }

    private static NemotronReference[] References(NemotronPlan plan, NemotronIdentities identities,
        SpeakerVoiceIndex library, AnalyzedSpeaker[] speakers, SpeakerAnalysisTurn[] clean, CancellationToken token, bool useAnonymousModes)
    {
        // Prefer a consistent same-session reference, even for a registered
        // role. Never use mixture embeddings to update a voice or a cluster.
        var voices = new List<NemotronReference>();
        foreach (var group in clean.Where(t => !speakers[t.Index].IsAttached)
                     .GroupBy(t => (Identity: speakers[t.Index].IdentityIndex!.Value,
                         Mode: useAnonymousModes || speakers[t.Index].RoleId.HasValue ? speakers[t.Index].CenterIndex : null)))
        {
            token.ThrowIfCancellationRequested();
            var role = speakers[group.First().Index].RoleId;
            var probes = group.SelectMany(t => plan.Intersect(t.StartSample, t.EndSample)
                    .Where(p => p.Solo && p.Probe >= 0 && p.Start >= t.StartSample && p.End <= t.EndSample &&
                        p.Length >= RATE && identities.Observation(p.Probe).Vector is not null))
                .DistinctBy(p => p.Probe).OrderByDescending(p => p.Length).Take(12).ToArray();
            if (probes.Length < 2 || SpeakerTurnWindows.Center(probes.Select(p =>
                identities.Observation(p.Probe).Vector!).ToArray()) is not { } center)
            {
                continue;
            }
            var selected = probes.Where(p => SpeakerAcousticProfile.Similarity(
                identities.Observation(p.Probe).Vector, center) >= .55).Take(3).ToArray();
            if (selected.Length >= 2 && selected.Sum(p => p.Length) >= SpeakerVoiceTraining.MINIMUM_REFERENCE_SAMPLES &&
                SpeakerTurnWindows.Center(selected.Select(p => identities.Observation(p.Probe).Vector!).ToArray()) is { } centroid)
            {
                var clips = selected.Select(p => new KoumoriAnalysisRange(p.Start, p.End)).ToArray();
                voices.Add(new(role, role.HasValue ? null : group.Key.Identity, null, clips, centroid)
                {
                    Mode = group.Key.Mode
                });
            }
        }
        foreach (var role in library.Search.Roles)
        {
            if (!voices.Any(v => v.Role == role) && library.Reference(role) is { } sample &&
                !string.IsNullOrEmpty(sample.Reference.AudioPath))
            {
                voices.Add(new(role, null, sample.Reference.AudioPath, [], sample.Embedding));
            }
        }
        return voices.ToArray();
    }

    internal void Apply(IReadOnlyList<NemotronScores> scores, AnalyzedSpeaker[] speakers, SpeakerAnalysisTurn[] turns)
    {
        if (scores.Count != Windows.Length || Windows.Index().Any(x =>
            scores[x.Index].Sond.Length != x.Item.References.Length || scores[x.Index].Cam.Length != x.Item.References.Length ||
            scores[x.Index].Sond.Any(p => !float.IsFinite(p) || p is < 0 or > 1.001f) ||
            scores[x.Index].Cam.Any(p => !double.IsFinite(p) || Math.Abs(p) > 1)))
        {
            throw new InvalidDataException("Incomplete SOND scores.");
        }
        var evidence = new Dictionary<int, List<NemotronEvidence>>();
        foreach (var (i, window) in Windows.Index())
        {
            var result = scores[i];
            var ranked = window.References.Index().Skip(window.Known).Select(x =>
                new NemotronCandidate(Voices[x.Item].Role, Voices[x.Item].Group, result.Sond[x.Index], result.Cam[x.Index]))
                .OrderByDescending(c => c.Sond).ToArray();
            foreach (var index in window.Turns.Where(j => !speakers[j].IdentityIndex.HasValue))
            {
                if (!evidence.TryGetValue(index, out var list))
                {
                    evidence[index] = list = [];
                }
                var unique = window.Target == index && result.Sond.Take(window.Known).All(p => p >= .50);
                list.Add(new(window.Start, window.End, window.Activity, window.Known, unique, ranked, window.Contextual));
            }
        }
        foreach (var (index, observations) in evidence)
        {
            var turn = turns[index] with { OverlapEvidence = observations };
            turns[index] = turn;
            if (turn.ReviewReason != "speaker_overlap" || observations.Any(e => !Agrees(e)))
            {
                continue;
            }
            var best = observations[0].Candidates[0];
            if (observations.Any(e => e.Candidates[0].Role != best.Role || e.Candidates[0].Group != best.Group) ||
                turn.SuggestedSpeakerId is { } prior && prior != best.Role)
            {
                continue;
            }
            // The two scores are not calibrated identity probabilities. Even
            // consensus remains a suggestion and cannot bypass manual review.
            speakers[index] = speakers[index] with
            {
                SuggestedSpeakerId = best.Role, IdentityIndex = best.Group,
                IdentitySource = best.Group.HasValue ? "anonymous" : "unassigned"
            };
            turns[index] = turn with { SuggestedSpeakerId = best.Role };
        }
    }

    private static bool Agrees(NemotronEvidence e)
    {
        if (!e.UniqueTarget || e.Known == 0 || e.Activity < .5 || e.Candidates.Length == 0)
        {
            return false;
        }
        var top = e.Candidates[0];
        var shortClip = e.End - e.Start < RATE / 2;
        return top.Sond >= (shortClip ? .75 : .5) && top.Cam >= (shortClip ? .65 : .60) &&
            e.Candidates.Skip(1).All(other => top.Sond - other.Sond >= .10 && top.Cam - other.Cam >= .10);
    }
}
