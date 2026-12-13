namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerVoiceIndex
{
    private readonly Dictionary<Guid, SpeakerEnrollment[]> samples;
    private readonly Dictionary<Guid, float[]?> centroids;

    internal SpeakerVoiceIndex(IEnumerable<SpeakerEnrollment> library, SpeakerRecognitionPolicy policy)
    {
        Policy = policy;
        samples = library.GroupBy(item => item.Reference.RoleId).ToDictionary(group => group.Key, group => group.ToArray());
        centroids = samples.ToDictionary(pair => pair.Key, pair =>
        {
            var profile = new SpeakerAcousticProfile(0);
            foreach (var sample in pair.Value)
            {
                profile.Observe(sample.Embedding, sample.Samples.Length);
            }
            return profile.Embedding;
        });
    }

    internal SpeakerSampleEvidence[] SampleEvidence(float[]? vector, IEnumerable<SpeakerMatchCandidate> candidates)
    {
        if (vector is null)
        {
            return [];
        }

        var result = new List<SpeakerSampleEvidence>();
        foreach (var candidate in candidates)
        {
            var recordings = samples[candidate.RoleId];
            var sum = new float[vector.Length];
            foreach (var sample in recordings)
            {
                for (var i = 0; i < sum.Length; i++)
                {
                    sum[i] += sample.Embedding[i];
                }
            }

            var peers = new float[sum.Length];
            for (var index = 0; index < recordings.Length; index++)
            {
                var clip = recordings[index].Embedding;
                for (var i = 0; i < peers.Length; i++)
                {
                    peers[i] = sum[i] - clip[i];
                }
                var score = SpeakerAcousticProfile.Similarity(vector, clip);
                result.Add(new(candidate.RoleId, index, score,
                    SpeakerAcousticProfile.Normalize(peers) ? SpeakerAcousticProfile.Similarity(clip, peers) : null));
            }
        }
        return result.ToArray();
    }

    internal SpeakerRecognitionPolicy Policy { get; }
    internal int Count => samples.Count;

    internal SpeakerEnrollment? Reference(Guid roleId) =>
        samples.GetValueOrDefault(roleId)?.Where(item => item.CanUseVoxLock)
            .MaxBy(item => SpeakerAcousticProfile.Similarity(centroids[roleId], item.Embedding));

    internal SpeakerMatchCandidate[] Rank(float[]? vector)
    {
        if (vector is null)
        {
            return [];
        }

        return samples.Select(pair =>
        {
            var score = SpeakerAcousticProfile.Similarity(vector, centroids[pair.Key]);
            var best = -1d;
            var supporting = 0;
            foreach (var sample in pair.Value)
            {
                var similarity = SpeakerAcousticProfile.Similarity(vector, sample.Embedding);
                best = Math.Max(best, similarity);
                if (similarity >= Policy.Suggestion)
                {
                    supporting++;
                }
            }

            return new SpeakerMatchCandidate(pair.Key, pair.Value[0].Reference.Name, score, best, supporting, pair.Value.Length);
        }).OrderByDescending(item => item.Score).ThenBy(item => item.RoleId).ToArray();
    }
}
