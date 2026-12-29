namespace AegiNext.Speech;

public static class SpeakerIdentityResolver
{
    public static AnalyzedSpeaker[] Resolve(IReadOnlyList<SpeakerAcousticProfile> profiles,
        IReadOnlyList<SpeakerInferenceTurn> turns, SpeakerVoiceIndex library)
    {
        var conflicts = Conflicts(turns);
        var speakers = profiles.Select(profile => Identify(profile, library)).ToArray();
        var identities = new Dictionary<int, List<SpeakerAcousticProfile>>();
        var named = new Dictionary<Guid, int>();
        var pending = new List<SpeakerAcousticProfile>();
        foreach (var group in profiles.OrderByDescending(item => speakers[item.Index].MatchScore)
                     .ThenByDescending(item => item.EvidenceSamples).ThenBy(item => item.Index))
        {
            var speaker = speakers[group.Index];
            if (speaker.RoleId is not { } role || group.IsSentence)
            {
                pending.Add(group);
                continue;
            }

            if (!named.TryGetValue(role, out var identity))
            {
                identity = group.Index;
                named.Add(role, identity);
                identities.Add(identity, []);
            }
            else if (Affinity(group, identities[identity], conflicts) < library.Policy.GroupSimilarity &&
                !IndependentMode(group, speaker, role, identities[identity], library, conflicts))
            {
                speakers[group.Index] = speaker with
                {
                    RoleId = null, SuggestedSpeakerId = role, DisplayName = $"S{group.Index + 1}",
                    IdentitySource = "suggestion", IdentityIndex = group.Index
                };
                continue;
            }

            identities[identity].Add(group);
            speakers[group.Index] = speaker with { IdentityIndex = identity };
        }

        var references = new SpeakerVideoIndex(named, identities, library.Policy);
        foreach (var group in pending)
        {
            speakers[group.Index] = speakers[group.Index] with { VideoEvidence = references.Match(group) };
        }
        var context = new SpeakerSentenceContext(profiles, turns, speakers.ToArray(), library.Policy, conflicts);
        var knownIdentities = new Dictionary<Guid, int>(named);
        ConfirmConsensus(pending, speakers, library, knownIdentities, conflicts);
        var anonymous = new List<int>();
        foreach (var group in pending)
        {
            var speaker = speakers[group.Index];
            if (!group.IsSentence && speaker.RoleId.HasValue)
            {
                continue;
            }
            var matches = speaker.VideoEvidence;
            var identity = group.Index;
            var winner = matches.FirstOrDefault();
            var role = speaker.RoleId;
            if (role is null && winner is not null && references.CanConfirm(speaker, matches))
            {
                role = winner.RoleId;
            }

            var source = speaker.RoleId.HasValue ? "library" : "video";
            if (role is null && context.Combine(group) is { } combined)
            {
                var contextual = references.Match(combined);
                if (contextual.Length != 0 && references.CanConfirm(speaker, contextual) &&
                    (winner is null || winner.RoleId == contextual[0].RoleId) &&
                    (speaker.SuggestedSpeakerId is null || speaker.SuggestedSpeakerId == contextual[0].RoleId))
                {
                    matches = contextual;
                    role = matches[0].RoleId;
                    source = "video_context";
                }
            }

            if (role is { } direct)
            {
                knownIdentities.TryAdd(direct, group.Index);
            }
            if (role is { } known && knownIdentities.TryGetValue(known, out var assigned) &&
                (group.IsSentence || !identities[assigned].Any(other => conflicts.Contains(Pair(group.Index, other.Index)))))
            {
                identity = assigned;
                if (!group.IsSentence)
                {
                    identities[assigned].Add(group);
                }
                speaker = speaker with
                {
                    RoleId = known, SuggestedSpeakerId = null, DisplayName = speakers[identity].DisplayName,
                    IdentitySource = source
                };
            }
            else if (speaker.RoleId is null && HasEvidence(group))
            {
                var best = library.Policy.GroupSimilarity;
                foreach (var other in anonymous)
                {
                    if (speaker.SuggestedSpeakerId.HasValue && identities[other].Any(member =>
                        speakers[member.Index].SuggestedSpeakerId is { } id && id != speaker.SuggestedSpeakerId))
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
                    identities.Add(identity, []);
                }
                identities[identity].Add(group);
            }
            if (speaker.RoleId is null && speaker.SuggestedSpeakerId is null && winner?.Score >= library.Policy.GroupSimilarity)
            {
                speaker = speaker with { SuggestedSpeakerId = winner.RoleId, IdentitySource = "suggestion" };
            }
            speakers[group.Index] = speaker with { IdentityIndex = identity, VideoEvidence = matches };
        }
        return speakers;
    }

    // Two modes of the same enrolled voice can be far apart. Both groups
    // already passed direct recognition. Require repeated independent votes
    // to retain this additional reference, and never bypass an overlap.
    private static bool IndependentMode(SpeakerAcousticProfile group, AnalyzedSpeaker speaker, Guid role,
        List<SpeakerAcousticProfile> members, SpeakerVoiceIndex library, HashSet<(int, int)> conflicts) =>
        library.Search.HasAdditionalCenters(role) &&
        speaker.Candidates.FirstOrDefault() is { SupportingClips: >= 2, SupportingSamples: >= 2 } &&
        !members.Any(other => conflicts.Contains(Pair(group.Index, other.Index)));

    private static void ConfirmConsensus(List<SpeakerAcousticProfile> pending, AnalyzedSpeaker[] speakers,
        SpeakerVoiceIndex library, Dictionary<Guid, int> identities,
        HashSet<(int, int)> conflicts)
    {
        var candidates = pending.Where(group => !group.IsSentence && HasEvidence(group) && Eligible(speakers[group.Index]));
        foreach (var group in candidates.GroupBy(item => speakers[item.Index].Candidates[0].RoleId))
        {
            var members = group.ToList();
            if (members.Count < 2 || members.Any(member => Affinity(member, members, conflicts) < library.Policy.GroupSimilarity))
            {
                continue;
            }

            var combined = new SpeakerAcousticProfile(members[0].Index);
            foreach (var member in members)
            {
                combined.Observe(member.Embedding!, checked((int)member.EvidenceSamples));
            }
            var verified = Identify(combined, library);
            if (verified.RoleId != group.Key)
            {
                continue;
            }

            var identity = members[0].Index;
            identities.Add(group.Key, identity);
            foreach (var member in members)
            {
                var speaker = speakers[member.Index];
                var evidence = members.Where(other => other != member).Select(other =>
                    new SpeakerVideoEvidence(other.Index, group.Key,
                        SpeakerAcousticProfile.Similarity(member.Embedding, other.Embedding),
                        other.Observations.Count(clip => SpeakerAcousticProfile.Similarity(member.Embedding, clip) >=
                            library.Policy.GroupSimilarity), verified.MatchScore));
                speakers[member.Index] = speaker with
                {
                    RoleId = group.Key, SuggestedSpeakerId = null, DisplayName = verified.DisplayName,
                    IdentityIndex = identity, IdentitySource = "video_consensus",
                    VideoEvidence = [.. evidence, .. speaker.VideoEvidence]
                };
            }
        }

        bool Eligible(AnalyzedSpeaker speaker)
        {
            if (speaker.RoleId.HasValue || speaker.SuggestedSpeakerId is not { } role || identities.ContainsKey(role) ||
                speaker.Candidates.FirstOrDefault() is not { SupportingClips: >= 2 } best || best.RoleId != role ||
                best.Score < library.Policy.Suggestion || speaker.VideoEvidence.Any(match =>
                    match.RoleId != role && match.Score >= library.Policy.GroupSimilarity))
            {
                return false;
            }
            return speaker.Candidates.Skip(1).All(rival => rival.SupportingClips == 0 &&
                best.Score - rival.Score >= SpeakerRecognitionPolicy.ROLE_MARGIN);
        }
    }

    private static AnalyzedSpeaker Identify(SpeakerAcousticProfile group, SpeakerVoiceIndex library)
    {
        var ranked = library.Rank(group.Embedding, out var samples);
        var votes = new Dictionary<Guid, int>();
        if (ranked.Length > 0)
        {
            foreach (var clip in group.Observations)
            {
                var choice = library.Search.TopTwo(clip);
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
        return new(SpeakerInferencePipeline.SpeakerId(group.Index), strong ? best!.RoleId : null,
            strong ? best!.Name : $"S{group.Index + 1}", best?.Score)
        {
            IdentitySource = strong ? "library" : suggested ? "suggestion" : "anonymous",
            SuggestedSpeakerId = !strong && suggested ? best!.RoleId : null,
            SampleEvidence = samples,
            EvidenceCount = group.Observations.Count,
            EvidenceSamples = group.EvidenceSamples,
            Candidates = ranked.Select(candidate => candidate with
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

    public static HashSet<(int, int)> Conflicts(IReadOnlyList<SpeakerInferenceTurn> turns)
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
