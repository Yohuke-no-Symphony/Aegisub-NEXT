namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerVectorSearch(IReadOnlyDictionary<Guid, float[]?> centroids)
{
    internal double? Score(float[]? vector, Guid roleId) =>
        vector is not null && centroids.TryGetValue(roleId, out var center)
            ? SpeakerAcousticProfile.Similarity(vector, center) : null;

    internal (Guid RoleId, double Score)[] TopTwo(float[]? vector)
    {
        if (vector is null || centroids.Count == 0)
        {
            return [];
        }

        (Guid RoleId, double Score) first = (Guid.Empty, double.NegativeInfinity);
        var second = first;
        foreach (var (id, center) in centroids)
        {
            var score = SpeakerAcousticProfile.Similarity(vector, center);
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
