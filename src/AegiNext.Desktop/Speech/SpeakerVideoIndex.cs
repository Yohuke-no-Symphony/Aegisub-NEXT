namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerVideoIndex
{
    private readonly Dictionary<Guid, SpeakerAcousticProfile[]> references;
    private readonly SpeakerRecognitionPolicy policy;

    internal SpeakerVideoIndex(IReadOnlyDictionary<Guid, int> named,
        IReadOnlyDictionary<int, List<SpeakerAcousticProfile>> groups, SpeakerRecognitionPolicy policy)
    {
        this.policy = policy;
        references = named.ToDictionary(pair => pair.Key, pair => groups[pair.Value].ToArray());
    }

    internal SpeakerVideoEvidence[] Match(SpeakerAcousticProfile query)
    {
        if (query.Embedding is null)
        {
            return [];
        }

        var matches = new List<SpeakerVideoEvidence>();
        foreach (var (role, groups) in references)
        {
            foreach (var anchor in groups)
            {
                var comparable = ExcludeSharedAudio(anchor, query);
                if (comparable.Embedding is null)
                {
                    continue;
                }

                var score = SpeakerAcousticProfile.Similarity(query.Embedding, comparable.Embedding);
                var votes = 0;
                foreach (var clip in comparable.Observations)
                {
                    if (SpeakerAcousticProfile.Similarity(query.Embedding, clip) >= policy.GroupSimilarity)
                    {
                        votes++;
                    }
                }
                if (score >= policy.Suggestion || votes > 0)
                {
                    matches.Add(new(anchor.Index, role, score, votes));
                }
            }
        }
        return matches.OrderByDescending(item => item.Score).ThenBy(item => item.GroupIndex).ToArray();
    }

    internal bool CanConfirm(AnalyzedSpeaker speaker, IReadOnlyList<SpeakerVideoEvidence> matches)
    {
        var winner = matches[0];
        if (winner.Score < policy.GroupSimilarity ||
            matches.Where(item => item.RoleId == winner.RoleId)
                .Sum(item => item.SupportingClips) < 2)
        {
            return false;
        }

        var rival = matches.FirstOrDefault(item => item.RoleId != winner.RoleId);
        if (rival is not null && winner.Score - rival.Score < SpeakerRecognitionPolicy.ROLE_MARGIN)
        {
            return false;
        }

        return !speaker.Candidates.Any(candidate => candidate.RoleId != winner.RoleId &&
            (candidate.SupportingClips > 0 || winner.Score - candidate.Score < SpeakerRecognitionPolicy.ROLE_MARGIN));
    }

    private static SpeakerAcousticProfile ExcludeSharedAudio(SpeakerAcousticProfile anchor, SpeakerAcousticProfile query)
    {
        if (!query.IsSentence || !anchor.Intervals.Any(Overlaps))
        {
            return anchor;
        }

        var remaining = new SpeakerAcousticProfile(anchor.Index);
        for (var index = 0; index < anchor.Intervals.Count; index++)
        {
            var sample = anchor.Intervals[index];
            if (!Overlaps(sample))
            {
                remaining.Observe(anchor.Observations[index], checked((int)(sample.End - sample.Start)), sample.Start);
            }
        }
        return remaining;

        bool Overlaps((long Start, long End) sample) => sample.Start >= 0 &&
            query.Intervals.Any(other => other.Start >= 0 && other.Start < sample.End && sample.Start < other.End);
    }
}
