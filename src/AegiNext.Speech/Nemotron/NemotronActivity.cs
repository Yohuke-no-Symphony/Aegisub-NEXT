namespace AegiNext.Speech;

public static class NemotronActivity
{
    public const int HOP = 160;
    public const int TRACKS = 8;

    public static SpeakerActivityInterval[] Intervals(float[] scores, long windowStart, long coreStart, long coreEnd)
    {
        const int tracks = TRACKS;
        var activity = NemotronPlan.Activity(scores, default);
        var result = new List<SpeakerActivityInterval>();
        for (var track = 0; track < tracks; track++)
        {
            for (var i = 0; i < activity.Length; i++)
            {
                if ((activity[i] & (1 << track)) == 0)
                {
                    continue;
                }
                var first = i;
                var probability = 0d;
                while (i < activity.Length && (activity[i] & (1 << track)) != 0)
                {
                    probability += 1 / (1 + Math.Exp(-scores[i * tracks + track]));
                    i++;
                }
                var start = Math.Max(coreStart, windowStart + first * HOP);
                var end = Math.Min(coreEnd, windowStart + i * HOP);
                if (end > start)
                {
                    result.Add(new(track, start, end, (float)(probability / (i - first))));
                }
            }
        }
        return result.ToArray();
    }
}
