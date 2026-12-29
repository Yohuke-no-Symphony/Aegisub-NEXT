using AegiNext.Koumori;

namespace AegiNext.Speech;

// Preserve candidate intervals verbatim. Only the sampling grid is partitioned.
// Half-open intervals sharing an endpoint do not count as simultaneous speech.
internal sealed class NemotronOverlapLayout
{
    private readonly long[] boundaries;
    private readonly bool[] shared;
    private readonly bool[] overlapping;

    internal NemotronOverlapLayout(IReadOnlyList<KoumoriAnalysisRange> cues, CancellationToken token)
    {
        overlapping = new bool[cues.Count];
        var cuts = new List<long>();
        var mixed = new List<bool>();
        var active = new HashSet<int>();
        var edges = cues.Index().SelectMany(x => new[]
        {
            (At: x.Item.StartSample, x.Index, Start: true),
            (At: x.Item.EndSample, x.Index, Start: false)
        }).OrderBy(x => x.At).ThenBy(x => x.Start);
        foreach (var edge in edges)
        {
            token.ThrowIfCancellationRequested();
            if (!edge.Start)
            {
                active.Remove(edge.Index);
            }
            else
            {
                if (active.Count > 0)
                {
                    overlapping[edge.Index] = true;
                    if (active.Count == 1)
                    {
                        overlapping[active.First()] = true;
                    }
                }
                active.Add(edge.Index);
            }
            if (cuts.Count == 0 || cuts[^1] != edge.At)
            {
                cuts.Add(edge.At);
                mixed.Add(false);
            }
            mixed[^1] = active.Count > 1;
        }
        // Split at the outer edges as well, so the verification window
        // cannot borrow speech just outside the original subtitle.
        var keep = cues.Index().Where(x => overlapping[x.Index])
            .SelectMany(x => new[] { x.Item.StartSample, x.Item.EndSample }).ToHashSet();
        boundaries = cuts.Where(keep.Contains).ToArray();
        shared = cuts.Index().Where(x => keep.Contains(x.Item)).Select(x => mixed[x.Index]).ToArray();
    }

    internal bool Overlaps(int index) => overlapping[index];

    internal IEnumerable<(long Start, long End, bool Shared)> Slice(long start, long end)
    {
        var pos = Array.BinarySearch(boundaries, start);
        pos = pos >= 0 ? pos + 1 : ~pos;
        while (start < end)
        {
            var stop = pos == boundaries.Length ? end : Math.Min(end, boundaries[pos]);
            yield return (start, stop, pos > 0 && shared[pos - 1]);
            start = stop;
            pos++;
        }
    }
}
