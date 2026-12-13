namespace AegiNext.Desktop.Speech;

internal static class SpeakerIdentityResolver
{
    internal static AnalyzedSpeaker[] Resolve(IReadOnlyList<SpeakerAcousticProfile> profiles,
        IReadOnlyList<SpeakerInferenceTurn> turns, SpeakerVoiceIndex library)
    {
        var conflicts = Conflicts(turns);
        var speakers = profiles.Select(profile => Identify(profile, library)).ToArray();
        var identities = new Dictionary<int, List<SpeakerAcousticProfile>>();
        var named = new Dictionary<Guid, int>();
        var anonymous = new List<int>();
        foreach (var group in profiles.OrderByDescending(item => speakers[item.Index].RoleId.HasValue)
                     .ThenByDescending(item => speakers[item.Index].MatchScore)
                     .ThenByDescending(item => item.EvidenceSamples).ThenBy(item => item.Index))
        {
            var speaker = speakers[group.Index];
            var identity = group.Index;
            if (speaker.RoleId is { } role)
            {
                if (!named.TryAdd(role, identity))
                {
                    var existing = named[role];
                    if (Affinity(group, identities[existing], conflicts) >= library.Policy.GroupSimilarity)
                    {
                        identity = existing;
                    }
                    else
                    {
                        speaker = speaker with { RoleId = null, SuggestedSpeakerId = role, DisplayName = $"S{group.Index + 1}" };
                    }
                }
            }
            else if (HasEvidence(group))
            {
                var best = library.Policy.GroupSimilarity;
                foreach (var other in anonymous)
                {
                    var suggested = speakers[other].SuggestedSpeakerId;
                    if (suggested.HasValue && speaker.SuggestedSpeakerId.HasValue && suggested != speaker.SuggestedSpeakerId)
                    {
                        continue;
                    }
                    var similarity = Affinity(group, identities[other], conflicts);
                    if (similarity >= best)
                    {
                        identity = other;
                        best = similarity;
                    }
                }
                if (identity == group.Index)
                {
                    anonymous.Add(identity);
                }
            }

            if (!identities.TryGetValue(identity, out var members))
            {
                members = [];
                identities.Add(identity, members);
            }
            members.Add(group);
            speakers[group.Index] = speaker with { IdentityIndex = identity };
        }
        return speakers;
    }

    private static AnalyzedSpeaker Identify(SpeakerAcousticProfile group, SpeakerVoiceIndex library)
    {
        var ranked = library.Rank(group.Embedding);
        var votes = new Dictionary<Guid, int>();
        if (ranked.Length > 0)
        {
            foreach (var clip in group.Observations)
            {
                var choice = library.Rank(clip);
                if (choice[0].Score >= library.Policy.Suggestion &&
                    (choice.Length == 1 || choice[0].Score - choice[1].Score >= SpeakerRecognitionPolicy.ROLE_MARGIN))
                {
                    var winner = choice[0].RoleId;
                    votes[winner] = votes.GetValueOrDefault(winner) + 1;
                }
            }
        }
        var best = ranked.FirstOrDefault();
        var suggested = best is not null && best.Score >= library.Policy.Suggestion;
        var strong = suggested && HasEvidence(group) && best!.Score >= library.Policy.Recognition &&
            best.SupportingSamples > 0 && votes.Keys.All(winner => winner == best.RoleId) &&
            (ranked.Length == 1 || best.Score - ranked[1].Score >= SpeakerRecognitionPolicy.ROLE_MARGIN);
        return new(SpeakerInferenceWorker.SpeakerId(group.Index), strong ? best!.RoleId : null,
            strong ? best!.Name : $"S{group.Index + 1}", best?.Score)
        {
            SuggestedSpeakerId = !strong && suggested ? best!.RoleId : null,
            SampleEvidence = library.SampleEvidence(group.Embedding, ranked.Take(2)),
            EvidenceCount = group.Observations.Count,
            EvidenceSamples = group.EvidenceSamples,
            Candidates = ranked.Take(2).Select(candidate => candidate with
            {
                SupportingClips = votes.GetValueOrDefault(candidate.RoleId)
            }).ToArray()
        };
    }

    private static bool HasEvidence(SpeakerAcousticProfile profile) =>
        profile.Embedding is not null && profile.EvidenceSamples >= SpeakerRecognitionPolicy.MINIMUM_EVIDENCE;

    private static double Affinity(SpeakerAcousticProfile group, List<SpeakerAcousticProfile> members,
        HashSet<(int, int)> conflicts)
    {
        var similarity = 1d;
        foreach (var other in members)
        {
            if (conflicts.Contains(Pair(group.Index, other.Index)))
            {
                return -1;
            }
            similarity = Math.Min(similarity, SpeakerAcousticProfile.Similarity(group.Embedding, other.Embedding));
        }
        return similarity;
    }

    private static HashSet<(int, int)> Conflicts(IReadOnlyList<SpeakerInferenceTurn> turns)
    {
        var overlaps = new Dictionary<(int, int), long>();
        var active = new List<SpeakerInferenceTurn>();
        foreach (var turn in turns.Where(item => item.IsOverlap).OrderBy(item => item.StartSample))
        {
            active.RemoveAll(other => other.EndSample <= turn.StartSample);
            foreach (var other in active)
            {
                if (other.Speaker != turn.Speaker)
                {
                    var key = Pair(turn.Speaker, other.Speaker);
                    overlaps[key] = overlaps.GetValueOrDefault(key) + Math.Min(other.EndSample, turn.EndSample) - turn.StartSample;
                }
            }
            active.Add(turn);
        }
        return overlaps.Where(item => item.Value >= SpeakerRecognitionPolicy.RELIABLE_OVERLAP).Select(item => item.Key).ToHashSet();
    }

    private static (int, int) Pair(int a, int b) => a < b ? (a, b) : (b, a);
}
