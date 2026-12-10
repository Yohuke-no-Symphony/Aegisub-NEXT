namespace AegiNext.Desktop.Speech;

internal static class SpeakerActivityMap
{
    internal static List<SpeakerInferenceTurn> Split(IReadOnlyList<SpeakerActivityInterval> intervals)
    {
        var events = intervals.Where(value => value.StartSample < value.EndSample)
            .SelectMany(value => new[] { (At: value.StartSample, value.Speaker, Delta: 1), (At: value.EndSample, value.Speaker, Delta: -1) })
            .OrderBy(value => value.At).GroupBy(value => value.At);
        var active = new Dictionary<int, int>();
        var turns = new List<SpeakerInferenceTurn>();
        var lastTurn = new Dictionary<int, int>();
        long previous = 0;
        foreach (var group in events)
        {
            var overlap = active.Count > 1;
            foreach (var speaker in active.Keys.Order())
            {
                if (previous == group.Key)
                {
                    continue;
                }
                if (lastTurn.TryGetValue(speaker, out var index) && turns[index].EndSample == previous &&
                    turns[index].IsOverlap == overlap)
                {
                    turns[index] = turns[index] with { EndSample = group.Key };
                }
                else
                {
                    lastTurn[speaker] = turns.Count;
                    turns.Add(new(speaker, previous, group.Key, overlap));
                }
            }
            foreach (var change in group)
            {
                var count = active.GetValueOrDefault(change.Speaker) + change.Delta;
                if (count == 0)
                {
                    active.Remove(change.Speaker);
                }
                else
                {
                    active[change.Speaker] = count;
                }
            }
            previous = group.Key;
        }
        return turns;
    }
}
