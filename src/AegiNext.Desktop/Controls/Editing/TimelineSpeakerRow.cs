using AegiNext.Core.Timing;
using AegiNext.Koumori;
using Avalonia.Media;

namespace AegiNext.Desktop.Controls;

internal sealed class TimelineSpeakerRow
{
    private readonly double[] maximumEnds;
    private readonly double[] starts;
    private readonly TimelineSpeakerTurn[] reliableStarts;
    private readonly TimelineSpeakerTurn[] reliableEnds;
    private static readonly MediaTimeBase sampleTimeBase = new(1, KoumoriAnalyzer.SAMPLE_RATE);

    internal TimelineSpeakerRow(Guid id, string name, string color, IEnumerable<TimelineSpeakerTurn> turns)
    {
        Id = id;
        Name = name;
        Accent = new SolidColorBrush(Color.Parse(color));
        Turns = turns.OrderBy(turn => turn.Start).ThenBy(turn => turn.End).ToArray();
        reliableStarts = Turns.Where(turn => !turn.NeedsReview).ToArray();
        reliableEnds = reliableStarts.OrderBy(turn => turn.End).ToArray();
        maximumEnds = new double[Turns.Count];
        starts = new double[Turns.Count];
        var maximum = 0d;
        for (var i = 0; i < Turns.Count; i++)
        {
            starts[i] = Seconds(Turns[i].Start);
            maximum = Math.Max(maximum, Seconds(Turns[i].End));
            maximumEnds[i] = maximum;
        }
    }

    internal Guid Id { get; }
    internal string Name { get; }
    internal IBrush Accent { get; }
    internal IReadOnlyList<TimelineSpeakerTurn> Turns { get; }

    internal IEnumerable<TimelineSpeakerTurn> InRange(double start, double end)
    {
        var low = 0;
        var high = maximumEnds.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (maximumEnds[middle] <= start)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }
        for (var i = low; i < Turns.Count && starts[i] < end; i++)
        {
            if (Seconds(Turns[i].End) > start)
            {
                yield return Turns[i];
            }
        }
    }

    internal KoumoriBoundary? ClosestBoundary(MediaTime value, KoumoriBoundaryKind kind, Guid? excludedCue)
    {
        var isStart = kind == KoumoriBoundaryKind.Start;
        var ordered = isStart ? reliableStarts : reliableEnds;
        var time = Seconds(value);
        var low = 0;
        var high = ordered.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (Seconds(isStart ? ordered[middle].Start : ordered[middle].End) < time)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }
        var before = low - 1;
        var after = low;
        if (before >= 0 && ordered[before].Id == excludedCue)
        {
            before--;
        }
        if (after < ordered.Length && ordered[after].Id == excludedCue)
        {
            after++;
        }
        if (before < 0 && after == ordered.Length)
        {
            return null;
        }
        var previous = before >= 0 ? (isStart ? ordered[before].Start : ordered[before].End) : (MediaTime?)null;
        var next = after < ordered.Length ? (isStart ? ordered[after].Start : ordered[after].End) : (MediaTime?)null;
        var candidate = previous is { } left && (next is null || time - Seconds(left) <= Seconds(next.Value) - time)
            ? left : next!.Value;
        return new(candidate.ToTimestamp(sampleTimeBase, MediaTimeRounding.TO_EVEN).Value, kind, 1, 0);
    }

    private static double Seconds(MediaTime time) => (double)time.Numerator / time.Denominator;
}
