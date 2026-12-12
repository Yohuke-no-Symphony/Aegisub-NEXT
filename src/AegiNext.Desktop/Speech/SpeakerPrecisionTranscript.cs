using System.Text;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerPrecisionTranscript(IReadOnlyList<KoumoriAnalysisRange>? ranges, int? maximumSnapMilliseconds)
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    private const int MIN_LINE = 3 * RATE / 20;
    private const int MIN_PHRASE = 3 * RATE / 4;
    private const int PHRASE_PAUSE = 7 * RATE / 20;
    private const int CUT_TOLERANCE = RATE / 8;
    private readonly long[] starts = (ranges ?? []).Select(range => range.StartSample).Distinct().Order().ToArray();
    private readonly long[] ends = (ranges ?? []).Select(range => range.EndSample).Distinct().Order().ToArray();
    private readonly int snapDistance = maximumSnapMilliseconds is { } ms ? Math.Min(RATE / 6, Math.Clamp(ms, 1, 1000) * RATE / 1000) : RATE / 6;

    internal List<SpeakerPrecisionLine> Collect(SpeakerPrecisionWindow window, IReadOnlyList<SpeakerRecognizedSegment> recognized, long origin)
    {
        var lines = new List<SpeakerPrecisionLine>();
        var previousEnd = window.Start;
        foreach (var segment in recognized.OrderBy(segment => segment.StartTimeUs))
        {
            foreach (var line in Phrases(window, segment, origin))
            {
                var midpoint = line.Start + (line.End - line.Start) / 2;
                if (midpoint < window.Start || midpoint >= window.End)
                {
                    continue;
                }

                var snappedStart = Math.Max(previousEnd, Nearest(line.Start, starts, snapDistance));
                var snappedEnd = Math.Min(window.End, Nearest(line.End, ends, snapDistance));
                if (snappedEnd - snappedStart < MIN_LINE)
                {
                    snappedStart = Math.Max(previousEnd, line.Start);
                    snappedEnd = Math.Min(window.End, line.End);
                }
                if (snappedEnd > snappedStart)
                {
                    lines.Add(line with { Start = snappedStart, End = snappedEnd });
                    previousEnd = snappedEnd;
                }
            }
        }
        return lines;
    }

    internal KoumoriAnalysisRange[] RepeatTargets(SpeakerPrecisionLine line, IReadOnlyList<SpeakerPrecisionLine> previous)
    {
        if (ranges is null || previous.Count == 0 || Normalize(line.Text) is not { Length: >= 12 } phrase)
        {
            return [];
        }

        var recent = previous.Reverse().TakeWhile(earlier => line.Start - earlier.End <= 6 * RATE).Take(3).ToArray();
        var preceding = string.Empty;
        foreach (var earlier in recent)
        {
            preceding = Normalize(earlier.Text) + preceding;
            if (preceding == phrase)
            {
                return ranges.Where(range => range.StartSample >= line.Start - RATE / 5 && range.StartSample < line.End &&
                    range.EndSample > line.Start && range.EndSample <= line.End + RATE / 2 &&
                    range.EndSample - range.StartSample is >= RATE / 4 and <= 3 * RATE)
                    .Distinct().OrderBy(range => range.StartSample).ToArray();
            }
        }
        return [];
    }

    private IEnumerable<SpeakerPrecisionLine> Phrases(SpeakerPrecisionWindow window, SpeakerRecognizedSegment segment, long origin)
    {
        var start = SpeakerAnalysisEngine.ToSample(segment.StartTimeUs - origin);
        var end = SpeakerAnalysisEngine.ToSample(segment.EndTimeUs - origin);
        var tokens = segment.Tokens;
        var first = 0;
        var from = tokens.Count > 0 && tokens[0].StartTimeUs is { } firstTime ? SpeakerAnalysisEngine.ToSample(firstTime - origin) : start;
        for (var index = 1; index < tokens.Count; index++)
        {
            var cut = tokens[index];
            var last = tokens[index - 1];
            if (cut.StartTimeUs is not { } nextTime || last.EndTimeUs is not { } previousTime || !IsPhraseStart(cut.Text, last.Text))
            {
                continue;
            }

            var next = SpeakerAnalysisEngine.ToSample(nextTime - origin);
            var previous = SpeakerAnalysisEngine.ToSample(previousTime - origin);
            var remains = end - next;
            var betweenWindows = next - from >= MIN_LINE && remains >= MIN_LINE &&
                (Math.Abs(next - window.Start) <= CUT_TOLERANCE || Math.Abs(next - window.End) <= CUT_TOLERANCE);
            var nearTimingBoundary = (HasBoundary(next, starts) || HasBoundary(previous, ends)) && !window.Region.ReviewActivity;
            if (betweenWindows || next - from >= MIN_PHRASE && remains >= MIN_PHRASE &&
                (next - previous >= PHRASE_PAUSE || EndsSentence(last.Text) || nearTimingBoundary))
            {
                var text = string.Concat(tokens.Skip(first).Take(index - first).Select(token => token.Text)).Trim();
                if (HasText(text))
                {
                    yield return MakeLine(from, Math.Clamp(previous, from, next), text, tokens, first, index);
                    first = index;
                    from = next;
                }
            }
        }

        var remainingText = first == 0 ? segment.Text : string.Concat(tokens.Skip(first).Select(token => token.Text)).Trim();
        if (HasText(remainingText))
        {
            yield return MakeLine(from, end, remainingText, tokens, first, tokens.Count);
        }
    }

    private static SpeakerPrecisionLine MakeLine(long from, long to, string text, IReadOnlyList<SpeakerRecognizedToken> tokens,
        int first, int end)
    {
        var lexicalLength = text.EnumerateRunes().Count(Rune.IsLetterOrDigit);
        var confidence = tokens.Skip(first).Take(end - first).Select(token => token.Probability).Average();
        var suspect = confidence is < 0.24 || to - from >= 4 * RATE && lexicalLength <= 2 ||
            (text.StartsWith('[') && text.EndsWith(']')) || (text.StartsWith('(') && text.EndsWith(')'));
        return new(from, to, text, suspect);
    }

    private static bool IsPhraseStart(string text, string previous)
    {
        var first = text.EnumerateRunes().FirstOrDefault();
        return Rune.IsWhiteSpace(first) || EndsSentence(previous) || first.Value is >= 0x3040 and <= 0x30ff or >= 0x3400 and <= 0x9fff or >= 0xac00 and <= 0xd7af;
    }

    private static bool EndsSentence(string text) => text.TrimEnd().LastOrDefault() is '.' or '!' or '?' or '。' or '！' or '？' or '…';

    private static bool HasText(string text) => text.EnumerateRunes().Any(Rune.IsLetterOrDigit);

    private static string Normalize(string text)
    {
        var normalized = new StringBuilder();
        foreach (var rune in text.EnumerateRunes().Where(Rune.IsLetterOrDigit))
        {
            normalized.Append(Rune.ToUpperInvariant(rune));
        }
        return normalized.ToString();
    }

    private static bool HasBoundary(long point, long[] boundaries) => Nearest(point, boundaries, CUT_TOLERANCE, long.MinValue) != long.MinValue;

    private static long Nearest(long point, long[] boundaries, int threshold, long? fallback = null)
    {
        var index = Array.BinarySearch(boundaries, point);
        if (index >= 0)
        {
            return point;
        }

        var next = ~index;
        if (next < boundaries.Length && boundaries[next] - point <= threshold &&
            (next == 0 || point - boundaries[next - 1] >= boundaries[next] - point))
        {
            return boundaries[next];
        }
        if (next > 0 && point - boundaries[next - 1] <= threshold)
        {
            return boundaries[next - 1];
        }
        return fallback ?? point;
    }
}
