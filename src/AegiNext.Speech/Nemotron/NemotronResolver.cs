using AegiNext.Core.Timing;
using AegiNext.Koumori;

namespace AegiNext.Speech;

internal sealed class NemotronResolver(NemotronPlan plan, NemotronIdentities identities)
{
    private const int RATE = NemotronPlan.RATE;
    private const int MIN = SpeakerTimingAlignment.MINIMUM_SAMPLES;
    private sealed record Piece(long Start, long End, int[] Indices, string Reason, int Probe,
        NemotronIdentity Identity, bool Overlap, long Clean, bool VerifiedSolo = false);

    internal (AnalyzedSpeaker[], SpeakerAnalysisTurn[]) Resolve(MediaTimeRange selection, CancellationToken token)
    {
        var pieces = new List<Piece>();
        var end = 0L;
        foreach (var (index, cue) in plan.Cues.Index().OrderBy(x => x.Item.StartSample))
        {
            token.ThrowIfCancellationRequested();
            AddExtras(pieces, end, cue.StartSample);
            if (plan.Layout.Overlaps(index))
            {
                pieces.Add(Original(cue.StartSample, cue.EndSample, plan.SourceIndices[index], "joint"));
            }
            else
            {
                AddCandidate(pieces, cue.StartSample, cue.EndSample, plan.SourceIndices[index]);
            }
            end = Math.Max(end, cue.EndSample);
        }
        AddExtras(pieces, end, plan.Length);
        var ordered = pieces.OrderBy(x => x.Start).ThenBy(x => x.End).ToArray();
        // Keep coincident original candidates, but never apply an ambiguous
        // overlap or propagate one role to both sides of a simultaneous cue.
        var disputed = new bool[ordered.Length];
        for (var i = 0; i < ordered.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            for (var j = i + 1; j < ordered.Length && ordered[j].Start < ordered[i].End; j++)
            {
                var x = ordered[i].Identity;
                var y = ordered[j].Identity;
                if (x.Role.HasValue && x.Role == y.Role || x.Group.HasValue && x.Group == y.Group)
                {
                    disputed[i] = disputed[j] = true;
                }
                ordered[i] = ordered[i] with { Overlap = true };
                ordered[j] = ordered[j] with { Overlap = true };
            }
        }
        var offset = SpeakerTimingRanges.Sample(selection.Start);
        var speakers = new AnalyzedSpeaker[ordered.Length];
        var turns = new SpeakerAnalysisTurn[ordered.Length];
        var named = new Dictionary<Guid, int>();
        var groups = new Dictionary<int, int>();
        for (var i = 0; i < ordered.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var part = ordered[i];
            var label = disputed[i] ? new NemotronIdentity(Conflict: true) : part.Identity;
            var matches = identities.Observation(part.Probe).Matches;
            var review = part.Overlap && !part.VerifiedSolo ||
                part.Reason is "joint_extra" or "nemotron_gap" || label.Conflict;
            var role = review ? null : label.Role;
            var suggestion = role is null ? label.Role ?? label.Suggestion : null;
            int? identity = null;
            if (role is { } id)
            {
                named.TryAdd(id, i);
                identity = named[id];
            }
            else if ((!part.Overlap || part.VerifiedSolo) && !label.Conflict && label.Group is { } group)
            {
                groups.TryAdd(group, i);
                identity = groups[group];
            }
            var reason = role.HasValue ? null : label.Conflict ? "speaker_identity_conflict" :
                part.Overlap ? "speaker_overlap" : part.Reason is "joint_extra" or "nemotron_gap" ?
                "speaker_fragment" : "speaker_identity_uncertain";
            var key = SpeakerInferencePipeline.SpeakerId(i);
            var first = matches.FirstOrDefault();
            var name = role.HasValue ? matches.FirstOrDefault(m => m.RoleId == role.Value)?.Name ?? string.Empty :
                identity.HasValue ? $"S{identity + 1}" : string.Empty;
            speakers[i] = new(key, role, name, first?.Score)
            {
                IdentitySource = !identity.HasValue ? "unassigned" : role.HasValue ? "joint" : "anonymous",
                IdentityIndex = identity, SuggestedSpeakerId = suggestion, Candidates = matches,
                EvidenceCount = label.Support, EvidenceSamples = part.Clean
            };
            var start = new MediaTime(offset + part.Start, RATE);
            var finish = new MediaTime(offset + part.End, RATE);
            turns[i] = new(i, key, part.Start, part.End, start < selection.Start ? selection.Start : start,
                finish > selection.End ? selection.End : finish, part.Overlap, reason, null)
            {
                CandidateIndices = part.Indices, TimingReason = part.Reason, VoiceProbe = part.Probe,
                SuggestedSpeakerId = suggestion, LocalCandidates = matches
            };
        }
        new NemotronSessionClusters(plan, identities).Apply(speakers, turns, token);
        return (speakers, turns);
    }

    private void AddExtras(List<Piece> items, long a, long b)
    {
        if (b - a < RATE)
        {
            return;
        }
        foreach (var part in plan.Intersect(a, b))
        {
            if (!part.Solo || part.Inside(a, b) < RATE || identities.Observation(part.Probe).Vector is null)
            {
                continue;
            }
            var start = Math.Max(a, part.Start);
            var end = Math.Min(b, part.End);
            // Merge adjacent tiles from a continuous activity stretch. Gap
            // proposals always require review and cannot automatically name a role.
            if (items.LastOrDefault() is { Reason: "joint_extra" } last && last.End == start &&
                Compatible(last.Probe, part.Probe))
            {
                items[^1] = last with { End = end, Clean = end - last.Start };
            }
            else
            {
                items.Add(new(start, end, [], "joint_extra", part.Probe, identities.Label(part.Probe), false, end - start));
            }
        }
    }

    private bool Compatible(int a, int b)
    {
        var left = identities.Label(a);
        var right = identities.Label(b);
        if (left.Conflict || right.Conflict ||
            left.Role.HasValue && right.Role.HasValue && left.Role != right.Role)
        {
            return false;
        }
        return left.Role.HasValue && left.Role == right.Role ||
            left.Group.HasValue && left.Group == right.Group ||
            SpeakerAcousticProfile.Similarity(identities.Observation(a).Vector, identities.Observation(b).Vector) >= .66;
    }

    // The solo windows are only for attribution. The full span (including
    // every interruption) is the unit returned to preview, audition and apply.
    private Piece Original(long a, long b, int index, string reason)
    {
        var solo = plan.Intersect(a, b).Where(x => x.Solo && x.Probe >= 0 &&
            x.Inside(a, b) >= RATE / 2 && identities.Observation(x.Probe).Vector is not null).ToArray();
        var clean = solo.Sum(x => x.Inside(a, b));
        if (solo.Length == 0)
        {
            // Fully nested or coincident speakers have no exclusive audio.
            // Never infer their identity from the outer speaker's neighbours.
            return new(a, b, [index], reason, -1, new(), true, 0);
        }

        var best = solo.MaxBy(p => p.Inside(a, b))!;
        var label = identities.Context(best);
        var direct = identities.Observation(best.Probe).Matches.FirstOrDefault();
        var verified = label.Group.HasValue || label.Role.HasValue && direct?.RoleId == label.Role &&
            direct.Score >= SpeakerRecognitionPolicy.CamPlus.Suggestion;
        foreach (var part in solo)
        {
            var other = identities.Context(part);
            var similarity = SpeakerAcousticProfile.Similarity(identities.Observation(best.Probe).Vector,
                identities.Observation(part.Probe).Vector);
            var same = label.Role.HasValue && other.Role == label.Role ||
                label.Group.HasValue && other.Group == label.Group;
            if (other.Conflict || identities.Different(best.Probe, part.Probe) ||
                !same && similarity < .30 ||
                (label.Role ?? label.Suggestion) is { } first &&
                (other.Role ?? other.Suggestion) is { } second && first != second)
            {
                return new(a, b, [index], reason, best.Probe, new(Conflict: true), true, clean);
            }
            verified &= same || similarity >= .55;
        }
        return new(a, b, [index], reason, best.Probe, label, true, clean, verified);
    }

    // A single timing candidate can contain two stable trajectories. Keep the
    // common interval on both trajectories, even when the second is nested.
    private bool TryTrajectories(List<Piece> items, NemotronInterval[] spans, long a, long b, int index)
    {
        var shared = spans.Where(x => x.Overlap).ToArray();
        if (shared.Length != 1 || shared[0].Inside(a, b) < RATE / 2 ||
            System.Numerics.BitOperations.PopCount((uint)shared[0].Mask) != 2)
        {
            return false;
        }
        var middle = shared[0];
        var left = spans.Where(x => x.Solo && x.End <= middle.Start).ToArray();
        var right = spans.Where(x => x.Solo && x.Start >= middle.End).ToArray();
        if (left.Length == 0 || right.Length == 0 ||
            left[^1].Inside(a, b) < RATE / 2 || right[0].Inside(a, b) < RATE / 2 ||
            left[^1].End != middle.Start || right[0].Start != middle.End ||
            (left[^1].Mask & middle.Mask) == 0 || (right[0].Mask & middle.Mask) == 0 ||
            left.Any(x => x.Mask != left[^1].Mask) || right.Any(x => x.Mask != right[0].Mask) ||
            spans.Any(x => x.Mask == 0 && x.Inside(a, b) >= RATE / 2))
        {
            return false;
        }
        var nested = left[^1].Mask == right[0].Mask;
        items.Add(Original(a, nested ? b : middle.End, index, "joint_split"));
        items.Add(Original(middle.Start, nested ? middle.End : b, index, "joint_split"));
        return true;
    }

    private void AddCandidate(List<Piece> items, long a, long b, int index)
    {
        var spans = plan.Intersect(a, b).ToArray();
        if (TryTrajectories(items, spans, a, b, index))
        {
            return;
        }
        var active = spans.Where(p => p.Mask != 0 && p.Inside(a, b) >= RATE / 5).ToArray();
        var cuts = new SortedSet<long> { a, b };
        // A second channel can flicker between solo and overlap. A sustained
        // entrance still deserves a boundary even if no individual run does.
        foreach (var span in spans.Where(x => x.Overlap))
        {
            var edge = span.Start;
            const int context = RATE * 3 / 5;
            if (edge - a < context || b - edge < context)
            {
                continue;
            }
            var before = spans.Where(x => x.Solo && (span.Mask & x.Mask) != 0 &&
                x.Inside(edge - context, edge) > 0).ToArray();
            var left = before.OrderByDescending(x => x.Inside(edge - context, edge)).FirstOrDefault();
            if (left is null || before.Where(x => x.Mask == left.Mask)
                    .Sum(x => x.Inside(edge - context, edge)) < context * .6)
            {
                continue;
            }
            var added = span.Mask & ~left.Mask;
            var after = spans.Where(x => (x.Mask & added) != 0).Sum(x => x.Inside(edge, edge + context));
            if (after >= context * .75)
            {
                cuts.Add(edge);
            }
        }
        for (var i = 1; i < active.Length; i++)
        {
            var left = active[i - 1];
            var right = active[i];
            if (left.Mask == right.Mask)
            {
                if (!identities.Different(left.Probe, right.Probe))
                {
                    continue;
                }
            }
            else if (left.Solo && right.Solo && Compatible(left.Probe, right.Probe))
            {
                continue;
            }
            // A brief second voice at an edge is an overlap flag, not two
            // additional subtitle boundaries around a tiny solo fragment.
            if ((left.Overlap || right.Overlap) &&
                (left.Inside(a, b) < RATE * .45 || right.Inside(a, b) < RATE * .45))
            {
                continue;
            }
            var cut = (left.End + right.Start) / 2;
            if (left.End == right.Start && left.Mask == right.Mask)
            {
                // A tile boundary is not an acoustic event. Prefer a real
                // timing peak and retain a conflict if no boundary is supported.
                var peak = plan.VerifiedBoundary(left.Probe, right.Probe);
                if (peak <= left.Start + MIN || peak >= right.End - MIN)
                {
                    continue;
                }
                cut = peak;
            }
            if (cut - a >= MIN && b - cut >= MIN)
            {
                cuts.Add(cut);
            }
        }

        foreach (var span in spans.Where(p => p.Mask == 0 && p.Inside(a, b) >= RATE / 2))
        {
            var start = Math.Max(a, span.Start);
            var end = Math.Min(b, span.End);
            var probe = plan.Hole(start, end);
            if (identities.Observation(probe).Vector is null)
            {
                continue;
            }
            // The diarizer may miss an entire short reply inside another cue.
            if (start == a && b - end < RATE / 2 || end == b && start - a < RATE / 2)
            {
                continue;
            }
            cuts.RemoveWhere(c => c > start && c < end);
            if (start - a >= MIN)
            {
                cuts.Add(start);
            }
            if (b - end >= MIN)
            {
                cuts.Add(end);
            }
        }
        var from = a;
        foreach (var to in cuts.Skip(1))
        {
            if (to < b && (to - from < MIN || b - to < MIN))
            {
                continue;
            }
            var p = spans.Where(x => x.Inside(from, to) > 0).ToArray();
            var overlapping = p.Where(x => x.Overlap).Sum(x => x.Inside(from, to));
            var solo = p.Where(x => x.Solo).OrderByDescending(x => x.Inside(from, to)).ToArray();
            var clean = solo.Sum(x => x.Inside(from, to));
            var overlap = overlapping >= MIN && overlapping * 4 >= to - from;
            var hole = p.FirstOrDefault(x => x.Mask == 0 && x.Inside(from, to) * 2 >= to - from);
            var choice = solo.FirstOrDefault();
            var probe = choice?.Probe ?? -1;
            var reason = cuts.Count > 2 ? "joint_split" : "joint";
            if (hole is not null)
            {
                probe = plan.Hole(Math.Max(a, hole.Start), Math.Min(b, hole.End));
                reason = "nemotron_gap";
            }
            var label = choice is not null && hole is null ? identities.Context(choice) : identities.Label(probe);
            var contradictory = solo.Where(x => x.Inside(from, to) >= RATE / 5)
                .Select(x => identities.Label(x.Probe)).ToArray();
            if (contradictory.Where(x => x.Role.HasValue).Select(x => x.Role).Distinct().Count() > 1 ||
                contradictory.Where(x => x.Group.HasValue).Select(x => x.Group).Distinct().Count() > 1 ||
                contradictory.Any(x => x.Group.HasValue) && contradictory.Any(x => x.Role.HasValue))
            {
                label = new(Conflict: true);
            }
            else if (overlap && choice is null)
            {
                // Use adjacent solo evidence only to suggest a name. The
                // mixture cannot establish which line belongs to which voice.
                var mask = p.Where(x => x.Overlap).OrderByDescending(x => x.Inside(from, to)).First().Mask;
                var neighbors = plan.Intersect(from - 2 * RATE, to + 2 * RATE)
                    .Where(x => x.Solo && (x.Mask & mask) != 0 && identities.Label(x.Probe).Role.HasValue)
                    .GroupBy(x => identities.Label(x.Probe).Role).ToArray();
                if (neighbors.Length == 1)
                {
                    probe = neighbors[0].First().Probe;
                    label = identities.Label(probe);
                }
            }
            if (!overlap && hole is null && (choice is null || clean * 2 < to - from))
            {
                label = new(Suggestion: label.Role ?? label.Suggestion);
            }
            items.Add(new(from, to, [index], reason, probe, label, overlap, clean));
            from = to;
        }
    }
}
