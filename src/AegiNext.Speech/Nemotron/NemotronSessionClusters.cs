namespace AegiNext.Speech;

// The resolver has already fixed the subtitle boundaries. Acoustic modes have
// their own review IDs. A proposed identity never authorizes a bulk write.
internal sealed class NemotronSessionClusters(NemotronPlan plan, NemotronIdentities ids)
{
    private const int RATE = NemotronPlan.RATE;
    private sealed record Center(int Index, Guid? Role, int? Source, float[] Vector,
        NemotronInterval[] Members, bool Mixed);

    private float[] Vector(NemotronInterval p) => ids.Observation(p.Probe).Vector!;

    internal void Apply(AnalyzedSpeaker[] speakers, SpeakerAnalysisTurn[] turns, CancellationToken token)
    {
        var clean = turns.Where(t => !t.IsOverlap && t.VoiceProbe >= 0 &&
            t.TimingReason is "joint" or "joint_split" &&
            t.ReviewReason is null or "speaker_identity_uncertain").ToArray();
        var probes = clean.Select(t => t.VoiceProbe).ToHashSet();
        var parts = plan.Parts.Where(p => p.Solo && probes.Contains(p.Probe) &&
            ids.Observation(p.Probe).Vector is not null).ToDictionary(p => p.Probe);
        var votes = new NemotronRoleVotes(parts.Values.Where(p => p.Length >= RATE)
            .OrderBy(p => p.Start).ToArray(), ids, token);
        var enrolled = parts.Values.Where(p => ids.IsDirect(p.Probe))
            .Select(p => ids.Label(p.Probe).Role).OfType<Guid>().ToHashSet();
        var centers = new List<Center>();
        var split = new HashSet<int>();
        var groups = clean.Where(t => speakers[t.Index].IdentityIndex.HasValue && parts.ContainsKey(t.VoiceProbe))
            .GroupBy(t => (Person: speakers[t.Index].IdentityIndex!.Value,
                Mode: speakers[t.Index].RoleId.HasValue ? ids.Mode(t.VoiceProbe) : null));
        foreach (var group in groups)
        {
            token.ThrowIfCancellationRequested();
            var first = speakers[group.First().Index];
            var members = group.Select(t => parts[t.VoiceProbe]).Where(p => p.Length >= RATE)
                .DistinctBy(p => p.Probe).OrderBy(p => p.Start).ToArray();
            var assessment = votes.Assess(members);
            var cut = first.RoleId.HasValue ? null : SceneCut(members, token);
            if (cut.HasValue)
            {
                split.Add(group.Key.Person);
            }
            foreach (var section in group.GroupBy(t => cut.HasValue && parts[t.VoiceProbe].Start >= cut.Value))
            {
                var items = section.ToArray();
                var samples = items.Select(t => parts[t.VoiceProbe]).Where(p => p.Length >= RATE)
                    .DistinctBy(p => p.Probe).ToArray();
                var (choice, mixed) = cut.HasValue ? votes.Assess(samples) : assessment;
                var index = cut.HasValue ? items[0].Index : group.Key.Person;
                var mode = first.RoleId.HasValue ? items[0].Index : index;
                // The registered roster can be incomplete. A vote is a review
                // hint, never grounds for assigning every member to a role.
                if (choice.HasValue && !enrolled.Contains(choice.Value))
                {
                    choice = null;
                }
                foreach (var item in items)
                {
                    var i = item.Index;
                    var speaker = speakers[i];
                    speakers[i] = speaker with
                    {
                        CenterIndex = mode, IdentityIndex = index, IsMixedGroup = mixed && speaker.RoleId is null
                    };
                    if (mixed && speaker.RoleId is null)
                    {
                        // Do not batch-assign or enroll a disputed cluster.
                        turns[i] = item with { ReviewReason = "speaker_identity_conflict" };
                    }
                    else if (speaker.RoleId is null && choice.HasValue && votes.For(item.VoiceProbe) == choice &&
                        (speaker.SuggestedSpeakerId is null || speaker.SuggestedSpeakerId == choice))
                    {
                        speakers[i] = speakers[i] with { SuggestedSpeakerId = choice };
                        turns[i] = item with { SuggestedSpeakerId = choice };
                    }
                }
                if (samples.Length >= 2 && SpeakerTurnWindows.Center(samples.Select(Vector).ToArray()) is { } center)
                {
                    centers.Add(new(index, first.RoleId, first.RoleId.HasValue ? null : group.Key.Person,
                        center, samples, mixed));
                }
            }
        }
        // An old group can include very short rows without a probe. Route
        // every such row to its own side of the break before filling holes.
        foreach (var turn in turns.Where(t => !speakers[t.Index].CenterIndex.HasValue))
        {
            var i = turn.Index;
            if (speakers[i].IdentityIndex is { } source && split.Contains(source))
            {
                var nearest = centers.Where(c => c.Source == source).MinBy(c => Distance(c, turn));
                if (nearest is not null)
                {
                    speakers[i] = speakers[i] with { IdentityIndex = nearest.Index, CenterIndex = nearest.Index };
                }
            }
        }
        foreach (var turn in clean)
        {
            token.ThrowIfCancellationRequested();
            if (speakers[turn.Index].IdentityIndex is null && parts.TryGetValue(turn.VoiceProbe, out var part))
            {
                TryAttach(turn, part, centers, speakers);
            }
        }
        RecoverFragments(speakers, turns);
    }

    private static long Distance(Center center, SpeakerAnalysisTurn t) => center.Members.Min(p =>
        Math.Max(0L, Math.Max(t.StartSample - p.End, p.Start - t.EndSample)));

    // Only split across a long absence if *both* halves prefer their own
    // independent references. A silence or an isolated outlier is insufficient.
    private long? SceneCut(NemotronInterval[] samples, CancellationToken token)
    {
        const int min = 8;
        if (samples.Length < 2 * min)
        {
            return null;
        }
        var cut = Enumerable.Range(min, samples.Length - 2 * min + 1)
            .MaxBy(i => samples[i].Start - samples[i - 1].End);
        if (samples[cut].Start - samples[cut - 1].End < 90L * RATE)
        {
            return null;
        }
        var left = samples[..cut];
        var right = samples[cut..];
        var a = SpeakerTurnWindows.Center(left.Select(Vector).ToArray());
        var b = SpeakerTurnWindows.Center(right.Select(Vector).ToArray());
        if (a is null || b is null || Similarity(a, b) > .90)
        {
            return null;
        }
        return Stable(left, b) && Stable(right, a) ? samples[cut].Start : null;

        bool Stable(NemotronInterval[] members, float[] other)
        {
            var sum = new float[other.Length];
            var peers = new float[other.Length];
            foreach (var p in members)
            {
                var v = Vector(p);
                for (var j = 0; j < sum.Length; j++)
                {
                    sum[j] += v[j];
                }
            }
            var count = 0;
            foreach (var p in members)
            {
                token.ThrowIfCancellationRequested();
                var v = Vector(p);
                for (var j = 0; j < peers.Length; j++)
                {
                    peers[j] = sum[j] - v[j];
                }
                if (SpeakerAcousticProfile.Normalize(peers) && Similarity(peers, v) - Similarity(other, v) >= .03)
                {
                    count++;
                }
            }
            return 5 * count >= 4 * members.Length;
        }
    }

    private static double Similarity(float[] x, float[] y) => SpeakerAcousticProfile.Similarity(x, y);

    private void TryAttach(SpeakerAnalysisTurn turn, NemotronInterval part, List<Center> centers,
        AnalyzedSpeaker[] speakers)
    {
        var vector = Vector(part);
        var top = centers.Select(c => (Center: c, Score: Similarity(vector, c.Vector)))
            .GroupBy(x => x.Center.Index).Select(g => g.MaxBy(x => x.Score))
            .OrderByDescending(x => x.Score).Take(2).ToArray();
        if (top.Length == 0 || top[0].Score < .55 || top.Length > 1 && top[0].Score - top[1].Score < .08)
        {
            return;
        }
        var target = top[0].Center;
        if (target.Role.HasValue || target.Mixed || Distance(target, turn) > 90L * RATE ||
            target.Members.Any(p => Math.Max(p.Start - part.End, part.Start - p.End) <= 4L * RATE &&
                ids.Separated(part, p)))
        {
            return;
        }
        // A weak permanent match is allowed to coexist with an anonymous
        // group. Attached probes do not alter that group's center.
        var i = turn.Index;
        speakers[i] = speakers[i] with
        {
            IdentitySource = "anonymous", IdentityIndex = target.Index, CenterIndex = target.Index,
            IsAttached = true
        };
    }

    private static void RecoverFragments(AnalyzedSpeaker[] speakers, SpeakerAnalysisTurn[] turns)
    {
        foreach (var group in turns.Where(t => t.CandidateIndices.Count == 1)
                     .GroupBy(t => t.CandidateIndices[0]))
        {
            if (group.Any(t => t.IsOverlap || t.ReviewReason == "speaker_identity_conflict"))
            {
                continue;
            }
            var sources = group.Where(t => t.TimingReason == "joint_split" &&
                speakers[t.Index].IdentityIndex.HasValue).ToArray();
            if (sources.Length == 0 || sources.Select(t => speakers[t.Index].IdentityIndex).Distinct().Count() != 1)
            {
                continue;
            }
            foreach (var gap in group.Where(t => t.TimingReason == "nemotron_gap"))
            {
                var source = sources.MinBy(t => Math.Max(t.StartSample - gap.EndSample, gap.StartSample - t.EndSample))!;
                if (source.EndSample != gap.StartSample && source.StartSample != gap.EndSample)
                {
                    continue;
                }
                var anchor = speakers[source.Index];
                var i = gap.Index;
                if (anchor.RoleId is { } role)
                {
                    if (!speakers[i].SuggestedSpeakerId.HasValue)
                    {
                        speakers[i] = speakers[i] with { SuggestedSpeakerId = role };
                        turns[i] = gap with { SuggestedSpeakerId = role };
                    }
                }
                else if (!speakers[i].SuggestedSpeakerId.HasValue)
                {
                    speakers[i] = speakers[i] with { IdentitySource = "anonymous",
                        IdentityIndex = anchor.IdentityIndex, CenterIndex = anchor.CenterIndex };
                }
            }
        }
    }
}
