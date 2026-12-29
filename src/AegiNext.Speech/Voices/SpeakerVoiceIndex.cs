namespace AegiNext.Speech;

public sealed class SpeakerVoiceIndex
{
    private readonly Dictionary<Guid, SpeakerVoiceMatcher> matchers = [];
    private readonly Dictionary<Guid, SpeakerEnrollment> references = [];

    public SpeakerVoiceIndex(IEnumerable<SpeakerEnrollment> library, SpeakerRecognitionPolicy policy,
        IReadOnlyList<SpeakerVoiceTemplate>? models = null, bool multiCenter = false)
    {
        Policy = policy;
        foreach (var model in models ?? [])
        {
            matchers.Add(model.RoleId, new(model.Name, model.Embeddings, model));
        }
        foreach (var group in library.GroupBy(item => item.Reference.RoleId))
        {
            var applied = matchers.TryGetValue(group.Key, out var matcher);
            if (!applied)
            {
                matcher = new(group.First().Reference.Name, group.Select(item => item.Embedding).ToArray());
                matchers.Add(group.Key, matcher);
            }
            var best = double.NegativeInfinity;
            foreach (var sample in group)
            {
                if (!sample.CanUseVoxLock)
                {
                    continue;
                }
                var score = SpeakerAcousticProfile.Similarity(matcher!.Centroid, sample.Embedding);
                if (score > best && (!applied || score >= policy.Suggestion))
                {
                    references[group.Key] = sample;
                    best = score;
                }
            }
        }
        Search = new(matchers.ToDictionary(pair => pair.Key, pair => pair.Value.Centroid),
            multiCenter ? matchers.ToDictionary(pair => pair.Key, pair => pair.Value.AdditionalCenters()) : null);
    }

    public SpeakerRecognitionPolicy Policy { get; }
    public SpeakerVectorSearch Search { get; }
    public int Count => matchers.Count;
    public SpeakerEnrollment? Reference(Guid roleId) => references.GetValueOrDefault(roleId);

    public SpeakerMatchCandidate[] Rank(float[]? vector) => Verify(vector, Search.TopTwo(vector), null);

    public SpeakerMatchCandidate[] Rank(float[]? vector, out SpeakerSampleEvidence[] evidence)
    {
        var details = new List<SpeakerSampleEvidence>();
        var candidates = Verify(vector, Search.TopTwo(vector), details);
        evidence = details.ToArray();
        return candidates;
    }

    public SpeakerMatchCandidate[] Verify(float[]? vector, (Guid RoleId, double Score)[] finalists,
        List<SpeakerSampleEvidence>? evidence = null)
    {
        if (vector is null)
        {
            return [];
        }
        var result = new SpeakerMatchCandidate[finalists.Length];
        for (var i = 0; i < finalists.Length; i++)
        {
            var (id, score) = finalists[i];
            result[i] = matchers[id].Verify(id, score, vector, Policy.Suggestion, evidence);
        }
        return result;
    }
}
