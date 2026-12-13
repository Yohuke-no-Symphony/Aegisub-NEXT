using AegiNext.Core.Timing;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerTimingRanges
{
    private static readonly MediaTimeBase sampleTimeBase = new(1, KoumoriAnalyzer.SAMPLE_RATE);

    internal static long Sample(MediaTime time) => time.ToTimestamp(sampleTimeBase, MediaTimeRounding.TO_EVEN).Value;

    internal static KoumoriAnalysisRange OnProjectGrid(MediaTimeRange range) => new(Sample(range.Start), Sample(range.End));

    internal static bool Covers(KoumoriAnalysisRange available, KoumoriAnalysisRange requested) =>
        available.StartSample <= requested.StartSample && available.EndSample >= requested.EndSample;

    internal static IReadOnlyList<KoumoriAnalysisRange> ToRequestSamples(IReadOnlyList<KoumoriSegment> segments,
        MediaTime timingOrigin, MediaTime mediaOrigin, MediaTimeRange request)
    {
        var start = Sample(mediaOrigin + request.Start - timingOrigin);
        var end = Sample(mediaOrigin + request.End - timingOrigin);
        return Clip(segments, new(start, end), null);
    }

    internal static IReadOnlyList<KoumoriAnalysisRange> Clip(IReadOnlyList<KoumoriSegment> segments,
        KoumoriAnalysisRange selection, List<int>? indices)
    {
        var ranges = new List<KoumoriAnalysisRange>();
        for (var index = 0; index < segments.Count; index++)
        {
            var segment = segments[index];
            var start = Math.Max(segment.StartSample, selection.StartSample);
            var end = Math.Min(segment.EndSample, selection.EndSample);
            if (end > start)
            {
                ranges.Add(new(start - selection.StartSample, end - selection.StartSample));
                indices?.Add(index);
            }
        }

        return ranges;
    }
}
