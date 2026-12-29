using AegiNext.Koumori;

namespace AegiNext.Speech;

// Only the generation coverage channel is needed for joint speaker review.
// One byte per slot and 10 ms frame. Store on the media grid, not relative to a cue.
public sealed record SpeakerFrameCoverage(long FirstSample, int Slots, byte[] Values)
{
    private const int HOP = KoumoriAnalyzer.HOP_SAMPLES;

    public static SpeakerFrameCoverage? Capture(KoumoriAnalysisResult result, CancellationToken token)
    {
        if (result.Generation is not { } trace)
        {
            return null;
        }
        var first = result.Range.StartSample / HOP * HOP;
        var count = checked((int)((result.Range.EndSample - first + HOP - 1) / HOP));
        if (first < trace.FirstSample || (first - trace.FirstSample) / HOP + count > trace.FrameCount)
        {
            return null;
        }
        var values = new byte[checked(count * trace.SlotCount)];
        for (var frame = 0; frame < count; frame++)
        {
            if ((frame & 1023) == 0)
            {
                token.ThrowIfCancellationRequested();
            }
            for (var slot = 0; slot < trace.SlotCount; slot++)
            {
                var value = trace.At(first + (long)frame * HOP, slot).Coverage;
                values[frame * trace.SlotCount + slot] = (byte)Math.Round(value * byte.MaxValue);
            }
        }
        return new(first, trace.SlotCount, values);
    }

    public bool Covers(KoumoriAnalysisRange range) =>
        Values is not null && Slots is > 0 and <= 32 && Values.Length % Slots == 0 &&
        FirstSample >= 0 && FirstSample % HOP == 0 && FirstSample <= range.StartSample &&
        range.EndSample - FirstSample <= (long)(Values.Length / Slots) * HOP;

    // A high score over the original sentence cannot establish activity in a hole.
    // Inspect the originating slot locally. Multiple confident slots are ambiguous,
    // not evidence for creating another subtitle or assigning another person.
    public bool Supports(long start, long end, int slot)
    {
        if (start >= end || slot < 0 || slot >= Slots || !Covers(new(start, end)))
        {
            return false;
        }
        var first = (int)((start - FirstSample) / HOP);
        var last = (int)((end - FirstSample + HOP - 1) / HOP);
        long strong = 0, shared = 0;
        for (var frame = first; frame < last; frame++)
        {
            var offset = frame * Slots;
            if (Values[offset + slot] < 192)
            {
                continue;
            }
            var at = FirstSample + (long)frame * HOP;
            var length = Math.Min(at + HOP, end) - Math.Max(at, start);
            strong += length;
            for (var other = 0; other < Slots; other++)
            {
                if (other != slot && Values[offset + other] >= 192)
                {
                    shared += length;
                    break;
                }
            }
        }
        return strong * 4 >= (end - start) * 3 && shared * 4 < end - start;
    }
}
