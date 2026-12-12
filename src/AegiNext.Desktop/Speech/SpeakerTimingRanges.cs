using AegiNext.Core.Timing;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerTimingRanges
{
    private static readonly MediaTimeBase sampleTimeBase = new(1, KoumoriAnalyzer.SAMPLE_RATE);

    internal static IReadOnlyList<KoumoriAnalysisRange> ToRequestSamples(IReadOnlyList<KoumoriSegment> segments,
        MediaTime timingOrigin, MediaTime mediaOrigin, MediaTimeRange request)
    {
        var offset = (timingOrigin - (mediaOrigin + request.Start)).ToTimestamp(sampleTimeBase, MediaTimeRounding.TO_EVEN).Value;
        var samples = request.Duration.ToTimestamp(sampleTimeBase, MediaTimeRounding.TO_EVEN).Value;
        var ranges = new List<KoumoriAnalysisRange>();
        foreach (var segment in segments)
        {
            var start = Math.Clamp(segment.StartSample + offset, 0, samples);
            var end = Math.Clamp(segment.EndSample + offset, 0, samples);
            if (end > start)
            {
                ranges.Add(new(start, end));
            }
        }

        return ranges;
    }
}
