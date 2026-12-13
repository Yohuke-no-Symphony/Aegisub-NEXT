namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerSentenceContext
{
    private const int NEIGHBORS = 2;
    private const int WINDOW = 4 * SpeakerWaveFile.SAMPLE_RATE;
    private readonly Dictionary<int, HashSet<int>> activity = [];
    private readonly HashSet<int> mixed = [];
    private readonly IReadOnlySet<(int, int)> conflicts;
    private readonly IReadOnlyList<SpeakerAcousticProfile> profiles;
    private readonly IReadOnlyList<AnalyzedSpeaker> initial;
    private readonly SpeakerRecognitionPolicy policy;

    internal SpeakerSentenceContext(IReadOnlyList<SpeakerAcousticProfile> profiles,
        IReadOnlyList<SpeakerInferenceTurn> turns, IReadOnlyList<AnalyzedSpeaker> initial, SpeakerRecognitionPolicy policy,
        IReadOnlySet<(int, int)> conflicts)
    {
        this.conflicts = conflicts;
        this.profiles = profiles;
        this.initial = initial;
        this.policy = policy;
        var ordered = turns.OrderBy(turn => turn.StartSample).ToArray();
        var cursor = 0;
        foreach (var phrase in profiles.Where(profile => profile.IsSentence && profile.Intervals.Count > 0)
                     .OrderBy(profile => profile.Intervals[0].Start))
        {
            var start = phrase.Intervals[0].Start;
            var end = phrase.Intervals[^1].End;
            while (cursor < ordered.Length && ordered[cursor].EndSample <= start)
            {
                cursor++;
            }
            var sources = new HashSet<int>();
            for (var i = cursor; i < ordered.Length && ordered[i].StartSample < end; i++)
            {
                var turn = ordered[i];
                if (turn.EndSample <= start)
                {
                    continue;
                }
                var raw = initial[turn.Speaker];
                if (turn.IsOverlap || raw.RoleId is null && HasCompetition(raw) ||
                    sources.Any(source => !Compatible(source, turn.Speaker)))
                {
                    mixed.Add(phrase.Index);
                    break;
                }
                sources.Add(turn.Speaker);
            }
            activity.Add(phrase.Index, sources);
        }
    }

    internal SpeakerAcousticProfile? Combine(SpeakerAcousticProfile phrase)
    {
        if (!phrase.IsSentence || phrase.Embedding is null || phrase.Intervals[0].Start < 0 ||
            mixed.Contains(phrase.Index))
        {
            return null;
        }
        var current = initial[phrase.Index];
        if (HasCompetition(current))
        {
            return null;
        }
        var combined = new SpeakerAcousticProfile(phrase.Index) { IsSentence = true };
        var role = CorroboratedRole(current);
        var groups = new HashSet<int>(activity[phrase.Index]);
        Append(phrase);
        Include(-1);
        Include(1);
        return combined.Observations.Count > phrase.Observations.Count &&
            combined.EvidenceSamples >= SpeakerRecognitionPolicy.MINIMUM_EVIDENCE &&
            SpeakerAcousticProfile.Similarity(phrase.Embedding, combined.Embedding) >= policy.GroupSimilarity
                ? combined : null;

        void Include(int direction)
        {
            for (var offset = 1; offset <= NEIGHBORS; offset++)
            {
                var index = phrase.Index + direction * offset;
                if (index < 0 || index >= profiles.Count)
                {
                    break;
                }
                var other = profiles[index];
                if (!other.IsSentence || other.Embedding is null || other.Intervals[0].Start < 0 ||
                    other.Intervals[0].Start - phrase.Intervals[^1].End > WINDOW ||
                    phrase.Intervals[0].Start - other.Intervals[^1].End > WINDOW)
                {
                    break;
                }
                var sources = activity[index];
                if (mixed.Contains(index) || sources.Any(source => groups.Any(group => !Compatible(group, source))))
                {
                    break;
                }
                var sameGroup = sources.Overlaps(activity[phrase.Index]);
                var candidate = CorroboratedRole(initial[index]);
                if (HasCompetition(initial[index]) || role.HasValue && candidate.HasValue && role != candidate ||
                    !sameGroup && !CommonVoice(phrase.Index, index) &&
                    SpeakerAcousticProfile.Similarity(phrase.Embedding, other.Embedding) < policy.Suggestion)
                {
                    break;
                }
                groups.UnionWith(sources);
                role ??= candidate;
                Append(other);
            }
        }

        void Append(SpeakerAcousticProfile profile)
        {
            for (var i = 0; i < profile.Observations.Count; i++)
            {
                var (start, end) = profile.Intervals[i];
                combined.Observe(profile.Observations[i], checked((int)(end - start)), start);
            }
        }
    }

    private bool HasCompetition(AnalyzedSpeaker speaker) =>
        speaker.Candidates.Count > 1 && speaker.Candidates[1].Score >= policy.Suggestion;

    private bool Compatible(int first, int second) =>
        first == second || !conflicts.Contains(first < second ? (first, second) : (second, first)) && CommonVoice(first, second);

    private bool CommonVoice(int first, int second) =>
        CorroboratedRole(initial[first]) is { } role && role == CorroboratedRole(initial[second]);

    private Guid? CorroboratedRole(AnalyzedSpeaker speaker)
    {
        if (speaker.RoleId is { } known)
        {
            return known;
        }
        var best = speaker.VideoEvidence.FirstOrDefault();
        if (best is null || best.Score < policy.Suggestion ||
            speaker.SuggestedSpeakerId is { } suggested && suggested != best.RoleId ||
            speaker.VideoEvidence.Any(other => other.RoleId != best.RoleId &&
                best.Score - other.Score < SpeakerRecognitionPolicy.ROLE_MARGIN))
        {
            return null;
        }
        return best.RoleId;
    }
}
