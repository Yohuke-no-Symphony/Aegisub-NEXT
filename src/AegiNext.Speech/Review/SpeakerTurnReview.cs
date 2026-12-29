namespace AegiNext.Speech;

internal static class SpeakerTurnReview
{
    private const int BLOCK = 45 * SpeakerWaveFile.SAMPLE_RATE;

    internal static List<SpeakerInferenceTurn> Apply(List<SpeakerInferenceTurn> turns, List<AnalyzedSpeaker> speakers,
        SpeakerVoiceIndex library, SpeakerTurnEmbeddings audio, Action<long, long> report)
    {
        var blocks = Enumerable.Range(0, turns.Count).GroupBy(i => turns[i].StartSample / BLOCK).ToArray();
        var total = turns.Sum(t => (long)SpeakerTurnWindows.Work(t)) + blocks.Length;
        var completed = 0L;
        report(0, total);
        var evidence = SpeakerTurnWindows.Measure(turns, speakers, library.Search, audio,
            count => report(completed += count, total));

        var seeds = evidence.OfType<SpeakerTurnEvidence>().Where(e => e.CanSeed).ToArray();
        var conflicts = SpeakerIdentityResolver.Conflicts(turns);
        var identities = speakers.Where(s => s.RoleId.HasValue && s.IdentityIndex.HasValue)
            .GroupBy(s => s.RoleId!.Value).ToDictionary(group => group.Key, group => group.First().IdentityIndex!.Value);
        var result = new List<SpeakerInferenceTurn>(turns.Count);
        foreach (var block in blocks)
        {
            var start = block.Key * BLOCK;
            var end = Math.Max(start + BLOCK, block.Max(i => turns[i].EndSample));
            var references = SpeakerSessionReferences.Build(seeds, start, end, library.Search, conflicts);
            foreach (var i in block)
            {
                var turn = turns[i];
                var speaker = speakers[turn.Speaker];
                if (evidence[i] is not { } item)
                {
                    // Leave extraction, overlaps and existing verification failures intact.
                    if (!turn.IsOverlap && turn.StemFile is null && turn.ReviewReason is null && speaker.RoleId.HasValue)
                    {
                        turn = Pending(turn);
                    }
                    result.Add(turn);
                    continue;
                }

                if (turn.ReviewReason is null && speaker.RoleId is { } assigned)
                {
                    if (!Supported(item.Vector, assigned, library.Search, references))
                    {
                        result.Add(Pending(turn));
                    }
                    else
                    {
                        AppendChecked(result, item);
                    }
                }
                else
                {
                    result.Add(Supplement(item, library, references, speakers, identities));
                }
            }
            report(++completed, total);
        }
        return result;
    }

    internal static bool Supported(float[] vector, Guid role, SpeakerVectorSearch search, SpeakerSessionReferences references)
    {
        var direct = search.Score(vector, role) ?? -1;
        var score = references.Support(role, vector, direct);
        if (score < .40)
        {
            return false;
        }
        if (direct >= .55)
        {
            return true;
        }
        var rival = references.Rival(role, vector);
        foreach (var other in search.Roles)
        {
            if (other != role)
            {
                rival = Math.Max(rival, references.Support(other, vector, search.Score(vector, other) ?? -1));
            }
        }
        return rival - score <= .08;
    }

    private static SpeakerInferenceTurn Supplement(SpeakerTurnEvidence item, SpeakerVoiceIndex library,
        SpeakerSessionReferences references, List<AnalyzedSpeaker> speakers, Dictionary<Guid, int> identities)
    {
        var turn = item.Turn;
        if (item.ChangeRisk)
        {
            return turn with { PreserveReview = true, ReviewReason = "speaker_identity_uncertain" };
        }
        var top = Guid.Empty;
        var first = -1d;
        var second = -1d;
        foreach (var role in library.Search.Roles)
        {
            var direct = library.Search.Score(item.Vector, role) ?? -1;
            var score = direct < .45 ? direct : references.Support(role, item.Vector, direct);
            if (score > first)
            {
                (second, first, top) = (first, score, role);
            }
            else
            {
                second = Math.Max(second, score);
            }
        }
        if (first < .70 || first - Math.Max(second, references.Rival(top, item.Vector)) < .08 ||
            !Supported(item.Vector, top, library.Search, references))
        {
            return turn;
        }
        var original = speakers[turn.Speaker];
        if (original.RoleId is { } previous && previous != top ||
            turn.SuggestedSpeakerId is { } suggested && suggested != top)
        {
            return Pending(turn);
        }

        // Never rewrite a diarization group's identity when the evidence only covers this one turn.
        var candidates = library.Rank(item.Vector, out var samples);
        var match = candidates.FirstOrDefault(c => c.RoleId == top);
        if (match is null)
        {
            return turn;
        }
        var index = speakers.Count;
        identities.TryAdd(top, index);
        speakers.Add(new(SpeakerInferencePipeline.SpeakerId(index), top, match.Name, first)
        {
            IdentityIndex = identities[top],
            IdentitySource = first > match.Score ? "video" : "library",
            Candidates = candidates,
            SampleEvidence = samples,
            EvidenceCount = 1,
            EvidenceSamples = item.Duration
        });
        return turn with { Speaker = index, ReviewReason = null, SuggestedSpeakerId = null, LocalCandidates = candidates };
    }

    private static SpeakerInferenceTurn Pending(SpeakerInferenceTurn turn) =>
        turn with { ReviewReason = "speaker_identity_conflict", PreserveReview = true };

    internal static void AppendChecked(List<SpeakerInferenceTurn> result, SpeakerTurnEvidence item)
    {
        var turn = item.Turn;
        var cursor = turn.StartSample;
        foreach (var (start, end) in item.WeakSpans)
        {
            if (cursor < start)
            {
                result.Add(turn with { StartSample = cursor, EndSample = start });
            }
            if (cursor == start && start > turn.StartSample)
            {
                result[^1] = result[^1] with { EndSample = end };
            }
            else
            {
                result.Add(Pending(turn with { StartSample = start, EndSample = end }));
            }
            cursor = end;
        }
        if (cursor < turn.EndSample)
        {
            result.Add(turn with { StartSample = cursor });
        }
    }
}
