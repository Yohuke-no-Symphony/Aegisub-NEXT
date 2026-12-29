namespace AegiNext.Speech;

public sealed class SpeakerVectorSearch(IReadOnlyDictionary<Guid, float[]?> centroids,
    IReadOnlyDictionary<Guid, float[][]>? additional = null)
{
    public IEnumerable<Guid> Roles => centroids.Keys;

    // Use the full reference centroid for ranking. Individual voice modes
    // can veto a choice, but do not compete as extra speaker candidates.
    public double CenterScore(float[] vector, Guid roleId) =>
        SpeakerAcousticProfile.Similarity(vector, centroids[roleId]);

    public double ModeScore(float[] vector, Guid roleId) =>
        additional?.GetValueOrDefault(roleId) is { Length: > 0 } modes
            ? modes.Max(mode => SpeakerAcousticProfile.Similarity(vector, mode))
            : CenterScore(vector, roleId);

    public bool HasAdditionalCenters(Guid roleId) => additional?.GetValueOrDefault(roleId) is { Length: > 0 };

    public double? Score(float[]? vector, Guid roleId) =>
        vector is not null && centroids.TryGetValue(roleId, out var center)
            ? RoleScore(vector, roleId, center) : null;

    private double RoleScore(float[] vector, Guid roleId, float[]? center)
    {
        var score = SpeakerAcousticProfile.Similarity(vector, center);
        if (additional is not null && additional.TryGetValue(roleId, out var modes))
        {
            // Give the smaller clusters a slight penalty. Only distinct roles
            // compete for the runner-up slot and the recognition margin.
            foreach (var mode in modes)
            {
                score = Math.Max(score, SpeakerAcousticProfile.Similarity(vector, mode) - .03);
            }
        }
        return score;
    }

    public (Guid RoleId, double Score)[] TopTwo(float[]? vector)
    {
        if (vector is null || centroids.Count == 0)
        {
            return [];
        }

        (Guid RoleId, double Score) first = (Guid.Empty, double.NegativeInfinity);
        var second = first;
        foreach (var (id, center) in centroids)
        {
            var score = RoleScore(vector, id, center);
            if (score > first.Score || score == first.Score && id.CompareTo(first.RoleId) < 0)
            {
                second = first;
                first = (id, score);
            }
            else if (score > second.Score || score == second.Score && id.CompareTo(second.RoleId) < 0)
            {
                second = (id, score);
            }
        }
        return centroids.Count == 1 ? [first] : [first, second];
    }
}
