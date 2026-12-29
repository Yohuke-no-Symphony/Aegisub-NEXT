using static AegiNext.Speech.SpeakerAcousticProfile;

namespace AegiNext.Speech;

internal sealed partial class NemotronSpeakerPrior
{
    private const long SceneGap = 90L * RATE;

    // This is the last pass. Never train a center on recovered rows and never
    // use the subtitle text, an inferred name or a mixture as a positive vote.
    private void Recluster(Roster roster, Person[] anchors, HashSet<int> reconciled,
        AnalyzedSpeaker[] speakers, SpeakerAnalysisTurn[] turns, CancellationToken token)
    {
        var removed = speakers.Where(s => s.IsMixedGroup && !s.RoleId.HasValue && s.IdentityIndex.HasValue)
            .Select(s => s.IdentityIndex!.Value).ToHashSet();
        if (roster.Expected > 0 && anchors.Length >= Math.Max(2, roster.Expected))
        {
            var sources = roster.Sources.ToLookup(kv => kv.Value, kv => kv.Key);
            foreach (var group in roster.Deferred)
            {
                token.ThrowIfCancellationRequested();
                if (!reconciled.Contains(group) && sources[group].Count() >= MainSupport &&
                    HasDistinctSpeakers(sources[group], anchors, roster, token))
                {
                    removed.Add(group);
                }
            }
        }
        if (removed.Count == 0)
        {
            return;
        }

        anchors = anchors.Where(p => !removed.Contains(p.Index)).ToArray();
        var retired = roster.People.Where(p => removed.Contains(p.Index)).ToArray();
        var remaining = roster.People.Where(p => !removed.Contains(p.Index) && !reconciled.Contains(p.Index))
            .ToArray();
        var clean = roster with
        {
            People = remaining,
            Sources = roster.Sources.Where(kv => !removed.Contains(kv.Value)).ToDictionary()
        };
        var candidates = remaining.Where(p => p.Modes.Sum(m => m.Support) >= MinimumVotes).ToArray();
        var residual = new List<SpeakerAnalysisTurn>();
        var releasedRows = new HashSet<int>();
        foreach (var turn in turns)
        {
            token.ThrowIfCancellationRequested();
            var i = turn.Index;
            var speaker = speakers[i];
            if (turn.OverlapEvidence.Count > 0)
            {
                turns[i] = RetireOverlapReferences(turn, removed);
            }
            if (speaker.RoleId.HasValue || speaker.IdentityIndex is { } existing && !removed.Contains(existing) ||
                speaker.IdentityIndex is null && retired.Length == 0)
            {
                continue;
            }
            var source = speaker.IdentityIndex;
            var released = source.HasValue;
            if (released)
            {
                releasedRows.Add(i);
                speaker = speaker with
                {
                    IdentityIndex = null, CenterIndex = null, IsAttached = false, IdentitySource = "unassigned",
                    EvidenceCount = 0, DisplayName = string.Empty, IsMixedGroup = false
                };
                speakers[i] = speaker;
            }
            if (turn.IsOverlap || turn.OverlapEvidence.Count > 0 || turn.IsolatedAudioPath is not null)
            {
                continue;
            }
            var gap = turn.TimingReason == "nemotron_gap";
            var conflict = turn.ReviewReason == "speaker_identity_conflict";
            if (!released && turn.TimingReason is not ("joint" or "joint_split" or "nemotron_gap"))
            {
                continue;
            }

            var probes = ReviewProbes(turn, out var spans);
            if (probes.Count == 0 || conflict && !released && probes.Count < 2 ||
                probes.Any(p => p < 0 || ids.Observation(p).Vector is null || ids.Label(p).Conflict))
            {
                continue;
            }
            // Retry rows for which deleting a rival can change the winner or margin.
            if (!released && !probes.Any(p => Competed(p, retired, candidates)))
            {
                continue;
            }
            var global = Consensus(probes, candidates, clean, gap);
            var local = LocalConsensus(turn, probes, anchors, clean);
            var match = global ?? local;
            if (match is not null && (local is null || local.Person.Index == match.Person.Index) &&
                (source is null || !roster.Blocked.Contains((source.Value, match.Person.Index))) &&
                !spans.Where(p => p.Solo).Any(p => SeparatedFrom(p, match.Person.Index, clean)))
            {
                var role = match.Person.Role;
                // An enrolled name stays a review proposal. Only an independent
                // local match can place it on the corresponding review track.
                if ((!role.HasValue || local is not null &&
                     (turn.SuggestedSpeakerId is null || turn.SuggestedSpeakerId == role)) &&
                    (turn.TimingReason != "joint_extra" || local is not null))
                {
                    speakers[i] = speaker with
                    {
                        IdentityIndex = match.Person.Index, CenterIndex = match.Mode.Index,
                        IdentitySource = role.HasValue ? "suggestion" : "anonymous",
                        IsAttached = true, SuggestedSpeakerId = role
                    };
                    turns[i] = turn with { SuggestedSpeakerId = role };
                    continue;
                }
            }

            // A single clean window may still belong to an unknown guest.
            // Keep these proposals separate from every confirmed identity.
            if (!conflict && turn.TimingReason != "joint_extra" && probes.Count == 1 &&
                probes[0] == turn.VoiceProbe && !clean.Sources.ContainsKey(turn.VoiceProbe))
            {
                residual.Add(turns[i]);
            }
        }
        RegroupResidual(residual, releasedRows, speakers, token);
    }

    // SOND scores still describe the original mixture. Don't link them to
    // whoever inherits the old representative turn after the split.
    private static SpeakerAnalysisTurn RetireOverlapReferences(SpeakerAnalysisTurn turn, HashSet<int> removed)
    {
        bool Retired(NemotronCandidate c) => c.Group is { } group && removed.Contains(group);
        if (!turn.OverlapEvidence.Any(e => e.Candidates.Any(Retired)))
        {
            return turn;
        }
        return turn with
        {
            OverlapEvidence = turn.OverlapEvidence.Select(e => e with
            {
                Candidates = e.Candidates.Select(c => Retired(c) ? c with { Group = null } : c).ToArray()
            }).ToArray()
        };
    }

    // A local decision needs two stable external references per window.
    // Exclude the entire cue so neighbouring windows cannot endorse each other.
    private Match? LocalConsensus(SpeakerAnalysisTurn turn, List<int> probes, Person[] anchors, Roster clean)
    {
        Match? best = null;
        foreach (var probe in probes)
        {
            if (NearbyOwner(probe, anchors, clean, SceneGap, turn) is not { } owner ||
                best is not null && best.Person.Index != owner ||
                clean.Sources.TryGetValue(probe, out var source) && source != owner)
            {
                return null;
            }
            var person = anchors.First(p => p.Index == owner);
            var vector = Vector(probe);
            // A different, protected guest still has a valid competing vote.
            if (Rank(vector, clean.People) is { } rival && clean.Deferred.Contains(rival.Person.Index))
            {
                return null;
            }
            if (ids.Label(probe).Role is { } confirmed && confirmed != person.Role ||
                Rank(vector, anchors) is { Score: >= .55, Margin: >= .08 } global && global.Person.Index != owner)
            {
                return null;
            }
            var current = Rank(vector, [person])!;
            if (best is null || current.Score > best.Score)
            {
                best = current;
            }
        }
        return best;
    }

    private bool Competed(int probe, Person[] retired, Person[] remaining)
    {
        var vector = Vector(probe);
        return Rank(vector, retired) is { Score: >= .55 } rival &&
            (Rank(vector, remaining) is not { } next || rival.Score > next.Score - .08);
    }

    private bool SeparatedFrom(NemotronInterval part, int owner, Roster roster) =>
        plan.Intersect(part.Start - 4L * RATE, part.End + 4L * RATE)
            .Any(p => roster.Sources.TryGetValue(p.Probe, out var peer) && peer == owner &&
                ids.Separated(p, part));

    // Within a deferred group, look for two different people in separate
    // scenes. A change of style, two modes of one person, or one outlier
    // cannot by itself justify dissolving the original identity.
    private bool HasDistinctSpeakers(IEnumerable<int> sources, Person[] anchors, Roster roster,
        CancellationToken token)
    {
        var votes = new List<(int Probe, Match Vote)>();
        foreach (var probe in sources)
        {
            token.ThrowIfCancellationRequested();
            if (Rank(Vector(probe), anchors) is { } vote &&
                SupportedNearby(probe, vote.Person.Index, anchors, roster, 60L * RATE))
            {
                votes.Add((probe, vote));
            }
        }
        var populations = votes.GroupBy(v => v.Vote.Person.Index)
            .Where(g => g.Count() >= 2 && g.Any(v => v.Vote is { Score: >= .55, Margin: >= .08 }))
            .Select(g => g.Select(v => v.Probe).OrderBy(p => plan.Windows[p].StartSample).ToArray())
            .OrderBy(group => plan.Windows[group[0]].StartSample).ToArray();
        for (var i = 0; i < populations.Length; i++)
        {
            var left = populations[i];
            foreach (var right in populations.Skip(i + 1))
            {
                if (plan.Windows[right[0]].StartSample - plan.Windows[left[^1]].EndSample >= SceneGap &&
                    MoreCoherent(left, right))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private bool MoreCoherent(int[] left, int[] right)
    {
        // Unit embeddings: squared norm of the mean, excluding the diagonal,
        // gives mean pairwise cosine without a quadratic similarity table.
        var a = NemotronWeightedKMeans.Mean(left.Select(Vector));
        var b = NemotronWeightedKMeans.Mean(right.Select(Vector));
        static double Within(float[] mean, int n) => (n * Similarity(mean, mean) - 1) / (n - 1);
        return (Within(a, left.Length) + Within(b, right.Length)) / 2 >= Similarity(a, b) + .03;
    }

    private void RegroupResidual(List<SpeakerAnalysisTurn> rows, HashSet<int> released,
        AnalyzedSpeaker[] speakers, CancellationToken token)
    {
        var parts = plan.Parts.Where(p => p.Probe >= 0).ToDictionary(p => p.Probe);
        var groups = new List<List<SpeakerAnalysisTurn>>();
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            var group = groups.LastOrDefault(g => row.StartSample - g[0].EndSample <= SceneGap &&
                g.All(other => other.EndSample <= row.StartSample &&
                    (other.SuggestedSpeakerId is null || row.SuggestedSpeakerId is null ||
                        other.SuggestedSpeakerId == row.SuggestedSpeakerId) &&
                    Similarity(Vector(other.VoiceProbe), Vector(row.VoiceProbe)) >= .55 &&
                    !(parts.TryGetValue(other.VoiceProbe, out var a) &&
                      parts.TryGetValue(row.VoiceProbe, out var b) && ids.Separated(a, b))));
            if (group is null)
            {
                groups.Add([row]);
            }
            else
            {
                group.Add(row);
            }
        }
        foreach (var group in groups)
        {
            if (!group.Any(t => released.Contains(t.Index)) ||
                group.Select(t => t.VoiceProbe).Distinct().Count() < MinimumVotes)
            {
                continue;
            }
            var id = group[0].Index;
            foreach (var row in group)
            {
                speakers[row.Index] = speakers[row.Index] with
                {
                    IdentitySource = "anonymous", IdentityIndex = id, CenterIndex = id, IsAttached = true
                };
            }
        }
    }
}
