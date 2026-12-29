using static AegiNext.Speech.SpeakerAcousticProfile;

namespace AegiNext.Speech;

internal sealed partial class NemotronSpeakerPrior
{
    private const int MinimumVotes = 3;
    private const int MainSupport = 6;
    private sealed record Roster(int Expected, Person[] People, HashSet<int> Deferred,
        Dictionary<int, int> Sources, HashSet<(int, int)> Blocked);
    private sealed record Match(Person Person, Mode Mode, double Score, double Margin);
    private Roster? finalRoster;

    // Run once after SOND and optional extraction. Neither their output nor
    // any proposal made here may train the centers or count as another vote.
    internal void ReviewFinal(AnalyzedSpeaker[] speakers, SpeakerAnalysisTurn[] turns, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var roster = finalRoster ?? Unconstrained(speakers, turns, token);
        var anchors = roster.People.Where(p => !roster.Deferred.Contains(p.Index) &&
            p.Modes.Sum(m => m.Support) >= MainSupport).ToArray();
        var reconciled = new HashSet<int>();
        if (roster.Expected > 0 && anchors.Length >= roster.Expected)
        {
            ReconcileSmallGroups(roster, anchors, speakers, turns, reconciled, token);
        }

        ReviewUnassigned(roster, reconciled, speakers, turns, token);
        Recluster(roster, anchors, reconciled, speakers, turns, token);
    }

    private void ReviewUnassigned(Roster roster, HashSet<int> reconciled, AnalyzedSpeaker[] speakers,
        SpeakerAnalysisTurn[] turns, CancellationToken token)
    {
        // Keep the original competitors until the final consistency check.
        var candidates = roster.People.Where(p => !reconciled.Contains(p.Index) &&
            p.Modes.Sum(m => m.Support) >= MinimumVotes).ToArray();
        if (candidates.Length == 0)
        {
            return;
        }
        foreach (var turn in turns)
        {
            token.ThrowIfCancellationRequested();
            var index = turn.Index;
            var speaker = speakers[index];
            if (speaker.RoleId.HasValue || speaker.IdentityIndex.HasValue || turn.IsOverlap ||
                turn.OverlapEvidence.Count > 0 || turn.IsolatedAudioPath is not null)
            {
                continue;
            }
            var gap = turn.TimingReason == "nemotron_gap" && turn.ReviewReason == "speaker_fragment";
            var conflict = roster.Expected > 0 && turn.TimingReason is "joint" or "joint_split" &&
                turn.ReviewReason == "speaker_identity_conflict";
            if (!gap && !conflict)
            {
                continue;
            }

            var probes = ReviewProbes(turn, out _);
            if (probes.Count == 0 || conflict && probes.Count < 2)
            {
                continue;
            }

            // A conflict is resolved only if every independent window agrees.
            // A partial or nested overlap never gets decided by its larger neighbor.
            var match = Consensus(probes, candidates, roster, gap);
            if (match is null)
            {
                continue;
            }
            if (match.Person.Role is { } role)
            {
                if (turn.SuggestedSpeakerId is null || turn.SuggestedSpeakerId == role)
                {
                    speakers[index] = speaker with { SuggestedSpeakerId = role };
                    turns[index] = turn with { SuggestedSpeakerId = role };
                }
            }
            else
            {
                speakers[index] = speaker with
                {
                    IdentityIndex = match.Person.Index, CenterIndex = match.Mode.Index,
                    IdentitySource = "anonymous", IsAttached = true,
                    SuggestedSpeakerId = null
                };
                turns[index] = turn with { SuggestedSpeakerId = null };
            }
        }
    }

    private List<int> ReviewProbes(SpeakerAnalysisTurn turn, out NemotronInterval[] spans)
    {
        spans = plan.Intersect(turn.StartSample, turn.EndSample).ToArray();
        if (spans.Any(p => p.Overlap))
        {
            return [];
        }
        var probes = spans.Where(p => p.Solo && p.Inside(turn.StartSample, turn.EndSample) >= RATE / 5)
            .Select(p => p.Probe).ToList();
        if (turn.TimingReason == "nemotron_gap")
        {
            var checks = plan.GapProbes(turn.VoiceProbe);
            if (checks.Count == 0 || turn.ReviewReason != "speaker_fragment")
            {
                return [];
            }
            probes.AddRange(checks);
        }
        return probes.Distinct().ToList();
    }

    // Without a count, keep the original centers for gap review.
    // Only explicit conflicting enrolment votes can retire a group.
    private Roster Unconstrained(AnalyzedSpeaker[] speakers, SpeakerAnalysisTurn[] turns, CancellationToken token)
    {
        var parts = plan.Parts.Where(p => p.Solo && p.Probe >= 0 && p.Length >= RATE)
            .ToDictionary(p => p.Probe);
        var sources = new Dictionary<int, int>();
        var modes = new Dictionary<int, List<Mode>>();
        var roles = new Dictionary<int, Guid?>();
        foreach (var group in turns.Where(t => t.TimingReason is "joint" or "joint_split" && !t.IsOverlap &&
                     t.ReviewReason is null or "speaker_identity_uncertain" && parts.ContainsKey(t.VoiceProbe) &&
                     !speakers[t.Index].IsAttached && speakers[t.Index].IdentityIndex.HasValue &&
                     ids.Observation(t.VoiceProbe).Vector is not null)
                     .GroupBy(t => (speakers[t.Index].IdentityIndex!.Value, speakers[t.Index].CenterIndex)))
        {
            token.ThrowIfCancellationRequested();
            var (person, mode) = group.Key;
            var samples = group.Select(t => t.VoiceProbe).Where(p => sources.TryAdd(p, person)).ToArray();
            if (samples.Length < MinimumVotes ||
                SpeakerTurnWindows.Center(samples.Select(Vector).ToArray()) is not { } center)
            {
                continue;
            }
            if (!modes.TryGetValue(person, out var list))
            {
                modes.Add(person, list = []);
            }
            list.Add(new(mode ?? person, center, samples.Length));
            roles[person] = speakers[group.First().Index].RoleId;
        }
        return new(0, modes.Select(kv => new Person(kv.Key, roles[kv.Key], kv.Value.ToArray())).ToArray(),
            [], sources, []);
    }

    private static Match? Rank(float[] vector, Person[] people)
    {
        Match? best = null;
        var second = -1d;
        foreach (var person in people)
        {
            var mode = person.Modes.MaxBy(m => Similarity(m.Center, vector))!;
            var score = Similarity(mode.Center, vector);
            if (best is null || score > best.Score)
            {
                second = best?.Score ?? second;
                best = new(person, mode, score, 0);
            }
            else
            {
                second = Math.Max(second, score);
            }
        }
        return best is null ? null : best with { Margin = best.Score - second };
    }

    private Match? Consensus(List<int> probes, Person[] candidates, Roster roster, bool gap)
    {
        Match? best = null;
        foreach (var probe in probes)
        {
            if (probe < 0 || ids.Label(probe).Conflict || ids.Observation(probe).Vector is not { } vector ||
                Rank(vector, candidates) is not { Score: >= .55, Mode.Support: >= MinimumVotes } vote ||
                roster.Deferred.Contains(vote.Person.Index) ||
                best is not null && best.Person.Index != vote.Person.Index ||
                ids.Label(probe).Role is { } confirmed && vote.Person.Role != confirmed ||
                roster.Sources.TryGetValue(probe, out var owner) && owner != vote.Person.Index)
            {
                return null;
            }
            if (vote.Margin < .08 && (!gap || !SupportedNearby(probe, vote.Person.Index, candidates, roster)))
            {
                return null;
            }
            if (best is null || vote.Score > best.Score)
            {
                best = vote;
            }
        }
        return best;
    }

    private bool SupportedNearby(int probe, int person, Person[] candidates, Roster roster,
        long radius = 30L * RATE) => NearbyOwner(probe, candidates, roster, radius) == person;

    private int? NearbyOwner(int probe, Person[] candidates, Roster roster, long radius,
        SpeakerAnalysisTurn? exclude = null)
    {
        var window = plan.Windows[probe];
        var scores = new List<(int Owner, double Score)>();
        foreach (var part in plan.Intersect(window.StartSample - radius, window.EndSample + radius))
        {
            if (!roster.Sources.TryGetValue(part.Probe, out var owner) ||
                part.End > window.StartSample && part.Start < window.EndSample ||
                exclude is not null && part.End > exclude.StartSample && part.Start < exclude.EndSample)
            {
                continue;
            }
            var reference = Vector(part.Probe);
            if (Rank(reference, candidates) is { Score: >= .55, Margin: >= .08 } stable &&
                stable.Person.Index == owner)
            {
                scores.Add((owner, Similarity(Vector(probe), reference)));
            }
        }
        if (scores.Count < 2)
        {
            return null;
        }
        var person = scores.MaxBy(s => s.Score).Owner;
        var support = scores.Where(s => s.Owner == person).Select(s => s.Score)
            .OrderDescending().Take(2).ToArray();
        return support.Length == 2 && support[1] >= .55 &&
            scores.All(s => s.Owner == person || s.Score <= support[1] - .08) ? person : null;
    }

    private void ReconcileSmallGroups(Roster roster, Person[] anchors, AnalyzedSpeaker[] speakers,
        SpeakerAnalysisTurn[] turns, HashSet<int> reconciled, CancellationToken token)
    {
        var members = turns.Where(t => speakers[t.Index].IdentityIndex.HasValue)
            .ToLookup(t => speakers[t.Index].IdentityIndex!.Value);
        var accepted = anchors.ToDictionary(p => p.Index, p => new List<int> { p.Index });
        var sources = roster.Sources.ToLookup(kv => kv.Value, kv => kv.Key);
        foreach (var group in roster.People.Where(p => roster.Deferred.Contains(p.Index)))
        {
            token.ThrowIfCancellationRequested();
            var probes = sources[group.Index].ToArray();
            if (probes.Length is < 2 or >= MainSupport || group.Role.HasValue)
            {
                continue;
            }
            var center = SpeakerTurnWindows.Center(probes.Select(Vector).ToArray());
            if (center is null || Rank(center, anchors) is not { Score: >= .55, Margin: >= .08 } vote ||
                vote.Person.Role.HasValue || vote.Mode.Support < MinimumVotes)
            {
                continue;
            }
            var target = vote.Person.Index;
            // A coherent minority can still be a different guest. Keep a
            // separate group whenever a probe disagrees or a scene veto exists.
            var pair = probes.Length == 2;
            if (pair && (vote.Score < .65 || vote.Margin < .10) ||
                probes.Any(p => Rank(Vector(p), anchors) is not { } single ||
                    single.Score < (pair ? .55 : .45) || single.Margin < (pair ? .07 : .04) ||
                    single.Person.Index != target) ||
                members[group.Index].Any(t => t.IsOverlap || t.OverlapEvidence.Count != 0 ||
                    t.ReviewReason is not (null or "speaker_identity_uncertain")) ||
                accepted[target].Any(other => roster.Blocked.Contains((group.Index, other)) ||
                    members[group.Index].Any(t => members[other].Any(u =>
                        t.StartSample < u.EndSample && u.StartSample < t.EndSample))))
            {
                continue;
            }
            accepted[target].Add(group.Index);
            reconciled.Add(group.Index);
            foreach (var row in members[group.Index])
            {
                speakers[row.Index] = speakers[row.Index] with
                {
                    IdentityIndex = target, CenterIndex = vote.Mode.Index, IsAttached = true
                };
            }
        }
    }
}
