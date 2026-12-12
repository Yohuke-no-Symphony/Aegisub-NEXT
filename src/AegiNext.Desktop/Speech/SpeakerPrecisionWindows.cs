using AegiNext.Koumori;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerPrecisionWindows
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    private const int MAIN_LIMIT = 12 * RATE;
    private const int RECOVERY_LIMIT = 7 * RATE;
    private const int MAIN_CONTEXT = RATE / 3;
    private const int RECOVERY_CONTEXT = RATE;
    private const int RECOVERY_MARGIN = 3 * RATE / 2;
    private const int LONG_UNSUPPORTED = 4 * RATE;
    private const int MIN_REGION = RATE / 5;
    private const int CANDIDATE_FRINGE = RATE / 2;
    private const int SAME_SPEAKER_GAP = 3 * RATE / 4;

    internal static SpeakerPrecisionWindow[] Plan(IReadOnlyList<SpeakerInferenceTurn> turns, IReadOnlyList<KoumoriAnalysisRange>? ranges,
        long sampleCount, bool targeted)
    {
        var candidates = Normalize(ranges ?? [], sampleCount);
        var regions = new List<SpeakerPrecisionRegion>();
        foreach (var turn in turns.Where(turn => turn.StartSample < turn.EndSample))
        {
            if (ranges is null || turn.RequiresTargetAudio || turn.StemFile is not null)
            {
                regions.Add(new(turn.StartSample, turn.EndSample, turn));
                continue;
            }

            var uncovered = Uncovered(turn.StartSample, turn.EndSample, candidates).ToArray();
            var longGaps = uncovered.Where(gap => gap.EndSample - gap.StartSample >= LONG_UNSUPPORTED).ToArray();
            var duration = turn.EndSample - turn.StartSample;
            if (longGaps.Length > 0 && uncovered.Sum(gap => gap.EndSample - gap.StartSample) * 2 >= duration)
            {
                regions.Add(new(turn.StartSample, turn.EndSample, turn, ReviewActivity: true, Unassigned: true));
                continue;
            }

            var offset = turn.StartSample;
            foreach (var gap in longGaps)
            {
                if (gap.StartSample > offset)
                {
                    regions.Add(new(offset, gap.StartSample, turn));
                }
                regions.Add(new(gap.StartSample, gap.EndSample, turn, ReviewActivity: true, Unassigned: true));
                offset = gap.EndSample;
            }
            if (offset < turn.EndSample)
            {
                regions.Add(new(offset, turn.EndSample, turn));
            }
        }

        if (!targeted)
        {
            var activity = Normalize(turns.Select(turn => new KoumoriAnalysisRange(turn.StartSample, turn.EndSample)), sampleCount);
            foreach (var candidate in candidates)
            {
                foreach (var range in Uncovered(candidate.StartSample, candidate.EndSample, activity))
                {
                    var minimum = range == candidate ? MIN_REGION : CANDIDATE_FRINGE;
                    if (range.EndSample - range.StartSample >= minimum)
                    {
                        regions.Add(new(range.StartSample, range.EndSample, null, Unassigned: true));
                    }
                }
            }
        }

        var ordered = MergeNearbySpeech(regions).ToArray();
        var boundaries = (ranges ?? []).SelectMany(range => new[] { range.StartSample, range.EndSample }).Distinct().Order().ToArray();
        var windows = new List<SpeakerPrecisionWindow>();
        var endSoFar = 0L;
        for (var index = 0; index < ordered.Length; index++)
        {
            var region = ordered[index];
            var following = index + 1 < ordered.Length ? ordered[index + 1].Start : sampleCount;
            var limitStart = index == 0 ? 0 : Math.Min(region.Start, endSoFar + (region.Start - endSoFar) / 2);
            var limitEnd = index + 1 == ordered.Length ? sampleCount : Math.Max(region.End, region.End + (following - region.End) / 2);
            endSoFar = Math.Max(endSoFar, region.End);
            if (!region.HasAudio)
            {
                windows.Add(new(region, region.Start, region.End, region.Start, region.End, region.Start, region.End));
                continue;
            }
            if (region.Turn is { StemFile: not null } stem)
            {
                limitStart = stem.StartSample;
                limitEnd = stem.EndSample;
            }
            if (region.ReviewActivity)
            {
                region = region with { Start = Math.Max(region.Start - RECOVERY_MARGIN, limitStart), End = Math.Min(region.End + RECOVERY_MARGIN, limitEnd) };
            }
            windows.AddRange(Split(region, region.Start, region.End, limitStart, limitEnd, region.ReviewActivity, boundaries));
        }
        return windows.ToArray();
    }

    private static IEnumerable<SpeakerPrecisionRegion> MergeNearbySpeech(IEnumerable<SpeakerPrecisionRegion> regions)
    {
        SpeakerPrecisionRegion? pending = null;
        foreach (var region in regions.OrderBy(region => region.Start).ThenBy(region => region.End))
        {
            if (pending is { Unassigned: false, Turn: { RequiresTargetAudio: false, StemFile: null } previous } &&
                region is { Unassigned: false, Turn: { RequiresTargetAudio: false, StemFile: null } current } &&
                previous.Speaker == current.Speaker && previous.ReviewReason == current.ReviewReason &&
                region.Start >= pending.End && region.Start - pending.End <= SAME_SPEAKER_GAP)
            {
                pending = pending with { End = region.End };
                continue;
            }

            if (pending is not null)
            {
                yield return pending;
            }
            pending = region;
        }
        if (pending is not null)
        {
            yield return pending;
        }
    }

    internal static IEnumerable<SpeakerPrecisionWindow> Recover(SpeakerPrecisionWindow previous, long start, long end) =>
        Split(previous.Region, start, end, previous.LimitStart, previous.LimitEnd, recovery: true, []);

    private static IEnumerable<SpeakerPrecisionWindow> Split(SpeakerPrecisionRegion region, long start, long end,
        long limitStart, long limitEnd, bool recovery, long[] boundaries)
    {
        var context = recovery ? RECOVERY_CONTEXT : MAIN_CONTEXT;
        var maxCore = (recovery ? RECOVERY_LIMIT : MAIN_LIMIT) - 2 * context;
        while (start < end)
        {
            var remaining = end - start;
            var count = (remaining + maxCore - 1) / maxCore;
            var cut = start + (remaining + count - 1) / count;
            if (count > 1)
            {
                var boundary = Array.BinarySearch(boundaries, cut);
                var preceding = boundary >= 0 ? boundary : ~boundary - 1;
                if (preceding >= 0 && boundaries[preceding] >= cut - context && boundaries[preceding] > start + MIN_REGION)
                {
                    cut = boundaries[preceding];
                }
            }
            yield return new(region, start, cut, Math.Max(start - context, limitStart), Math.Min(cut + context, limitEnd), limitStart, limitEnd);
            start = cut;
        }
    }

    internal static IEnumerable<KoumoriAnalysisRange> Uncovered(long start, long end, IReadOnlyList<KoumoriAnalysisRange> coverage)
    {
        var index = 0;
        var upper = coverage.Count;
        while (index < upper)
        {
            var middle = index + (upper - index) / 2;
            if (coverage[middle].EndSample <= start)
            {
                index = middle + 1;
            }
            else
            {
                upper = middle;
            }
        }

        for (; index < coverage.Count && coverage[index].StartSample < end; index++)
        {
            var covered = coverage[index];
            if (covered.StartSample > start)
            {
                yield return new(start, covered.StartSample);
            }
            start = Math.Max(start, covered.EndSample);
        }
        if (start < end)
        {
            yield return new(start, end);
        }
    }

    internal static List<KoumoriAnalysisRange> Normalize(IEnumerable<KoumoriAnalysisRange> ranges, long sampleCount)
    {
        var normalized = new List<KoumoriAnalysisRange>();
        foreach (var range in ranges.Select(range => new KoumoriAnalysisRange(Math.Clamp(range.StartSample, 0, sampleCount),
            Math.Clamp(range.EndSample, 0, sampleCount))).Where(range => range.StartSample < range.EndSample).OrderBy(range => range.StartSample))
        {
            if (normalized.Count > 0 && range.StartSample <= normalized[^1].EndSample)
            {
                normalized[^1] = normalized[^1] with { EndSample = Math.Max(normalized[^1].EndSample, range.EndSample) };
            }
            else
            {
                normalized.Add(range);
            }
        }
        return normalized;
    }
}
