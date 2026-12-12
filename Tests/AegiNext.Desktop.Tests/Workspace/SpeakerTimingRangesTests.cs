using AegiNext.Core.Timing;
using AegiNext.Desktop.Speech;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class SpeakerTimingRangesTests
{
    [Fact]
    public void TranslatesLateTimingCandidatesToTheExcerptAndClipsAtBothEnds()
    {
        const long rate = KoumoriAnalyzer.SAMPLE_RATE;
        const long second180 = 180 * rate;
        KoumoriSegment[] segments =
        [
            new(second180 - 100, second180 + 23, 1, 0),
            new(second180 + 29, second180 + 47, 1, 0),
            new(second180 + 35, second180 + 53, 1, 1),
            new(second180 + 75, second180 + 101, 1, 0),
            new(second180 + 103, second180 + 105, 1, 0)
        ];
        var request = new MediaTimeRange(new(second180 - 7_991, rate), new(second180 - 7_900, rate));

        var ranges = SpeakerTimingRanges.ToRequestSamples(segments, new(1), new(3, 2), request);

        Assert.Equal([new(0, 14), new(20, 38), new(26, 44), new(66, 91)], ranges);
    }
}
