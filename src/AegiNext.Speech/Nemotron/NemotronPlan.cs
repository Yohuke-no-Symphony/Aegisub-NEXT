using System.Numerics;
using AegiNext.Koumori;

namespace AegiNext.Speech;

// A turn, an activity interval and a voice sample are deliberately different units.
// Several cues may share one probe. Adjacent probes may expose a swap on a single track.
internal sealed record NemotronInterval(long Start, long End, int Mask, int Probe = -1, bool Shared = false)
{
    internal long Length => End - Start;
    internal bool Solo => !Shared && BitOperations.IsPow2((uint)Mask);
    internal bool Overlap => Shared || Mask != 0 && !Solo;
    internal long Inside(long start, long end) => Math.Max(0, Math.Min(end, End) - Math.Max(start, Start));
}

internal sealed class NemotronPlan
{
    internal const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    private const int HOP = NemotronActivity.HOP;
    private readonly List<NemotronInterval> parts = [];
    private readonly Dictionary<int, int[]> supportedGaps = [];
    internal IReadOnlyList<int> GapProbes(int probe) => supportedGaps.GetValueOrDefault(probe) ?? [];
    private readonly List<KoumoriAnalysisRange> windows = [];
    private readonly Dictionary<KoumoriAnalysisRange, int> probes = [];
    internal IReadOnlyList<NemotronInterval> Parts => parts;
    internal IReadOnlyList<KoumoriAnalysisRange> Windows => windows;
    internal IReadOnlyList<KoumoriAnalysisRange> Cues { get; }
    internal IReadOnlyList<int> SourceIndices { get; }
    internal long[] Peaks { get; }
    internal NemotronOverlapLayout Layout { get; }
    internal long Length { get; }

    internal NemotronPlan(float[] logits, SpeakerPrecisionTiming timing, KoumoriAnalysisRange range, CancellationToken token)
    {
        Length = range.EndSample - range.StartSample;
        Cues = timing.Ranges!;
        SourceIndices = timing.CandidateIndices;
        Layout = new(Cues, token);
        Peaks = timing.Original!.GenerationPeaks.Select(p => p.Sample - range.StartSample)
            .Where(p => p > 0 && p < Length).Distinct().Order().ToArray();
        var masks = Activity(logits, token);
        for (var frame = 0; frame < masks.Length;)
        {
            var from = frame;
            var mask = masks[frame++];
            while (frame < masks.Length && masks[frame] == mask)
            {
                frame++;
            }
            var a = (long)from * HOP;
            var b = Math.Min((long)frame * HOP, Length);
            if (a >= b)
            {
                break;
            }
            // Tile long solo spans without repeatedly encoding the same audio.
            foreach (var (left, right, shared) in Layout.Slice(a, b))
            {
                var solo = !shared && BitOperations.IsPow2((uint)mask);
                var tiles = solo ? (int)((right - left + 4 * RATE - 1) / (4 * RATE)) : 1;
                for (var k = 0; k < tiles; k++)
                {
                    var start = left + (right - left) * k / tiles;
                    var end = left + (right - left) * (k + 1) / tiles;
                    var index = solo && end - start >= RATE / 2 ? Add(start, end) : -1;
                    parts.Add(new(start, end, mask, index, shared));
                }
            }
        }
        if (parts.Count == 0 || parts[^1].End < Length)
        {
            parts.Add(new(parts.Count == 0 ? 0 : parts[^1].End, Length, 0));
        }
        // Never synthesize a Nemotron track from subtitle coverage. Only take
        // additional voice samples inside an actual non-overlapping timing cue.
        var coverage = timing.Coverage ?? SpeakerFrameCoverage.Capture(timing.Original!, token);
        foreach (var (index, cue) in Cues.Index())
        {
            token.ThrowIfCancellationRequested();
            if (Layout.Overlaps(index))
            {
                continue;
            }
            foreach (var part in Intersect(cue.StartSample, cue.EndSample))
            {
                if (part.Mask != 0 || part.Inside(cue.StartSample, cue.EndSample) < RATE / 2)
                {
                    continue;
                }
                var left = Math.Max(cue.StartSample, part.Start);
                var right = Math.Min(cue.EndSample, part.End);
                // The original probe drives segmentation even when the
                // coverage is weak. Gate only the new identity review.
                var first = Add(left, Math.Min(right, left + 4 * RATE));
                if (coverage is null)
                {
                    continue;
                }
                var slot = timing.Original!.Segments[SourceIndices[index]].Slot;
                if (!coverage.Supports(range.StartSample + left, range.StartSample + right, slot))
                {
                    continue;
                }
                // Check the whole gap. Equal-sized independent windows
                // avoid a tail of a few frames deciding a long sentence.
                var count = (int)((right - left + 4 * RATE - 1) / (4 * RATE));
                var checks = new int[count];
                for (var i = 0; i < count; i++)
                {
                    checks[i] = Add(left + (right - left) * i / count,
                        left + (right - left) * (i + 1) / count);
                }
                supportedGaps.Add(first, checks);
            }
        }
    }

    private readonly Dictionary<(int, int), long> verified = [];
    internal long VerifiedBoundary(int left, int right) => verified.GetValueOrDefault((left, right), -1);

    // Request one sparse recheck at actual subtitle peaks, never at arbitrary
    // four-second tile edges. Rechecks do not contribute to speaker enrollment.
    internal async Task VerifyChangesAsync(NemotronIdentities identities,
        Func<KoumoriAnalysisRange[], Task<IReadOnlyList<SpeakerCamObservation>>> evaluate, CancellationToken token)
    {
        var pairs = new List<(int Left, int Right, long Cut)>();
        var checks = new List<KoumoriAnalysisRange>();
        for (var i = 1; i < parts.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var left = parts[i - 1];
            var right = parts[i];
            if (left.Mask != right.Mask || !left.Solo || left.Probe < 0 || right.Probe < 0 ||
                !identities.Different(left.Probe, right.Probe))
            {
                continue;
            }
            var pos = Array.BinarySearch(Peaks, right.Start);
            pos = pos < 0 ? ~pos : pos;
            var cut = Peaks.Skip(Math.Max(0, pos - 1)).Take(2)
                .Where(p => Math.Abs(p - right.Start) <= RATE && p - left.Start >= RATE && right.End - p >= RATE)
                .OrderBy(p => Math.Abs(p - right.Start)).FirstOrDefault();
            if (cut == 0 || !Cues.Any(c => c.StartSample < cut && cut < c.EndSample))
            {
                continue;
            }
            pairs.Add((left.Probe, right.Probe, cut));
            checks.Add(new(cut - RATE, cut));
            checks.Add(new(cut, cut + RATE));
        }
        if (checks.Count == 0)
        {
            return;
        }
        var measured = await evaluate(checks.ToArray()).ConfigureAwait(false);
        if (measured.Count != checks.Count)
        {
            throw new InvalidDataException("Incomplete Nemotron boundary observations.");
        }
        for (var i = 0; i < pairs.Count; i++)
        {
            var (left, right, cut) = pairs[i];
            var a = identities.Observation(left).Vector;
            var b = identities.Observation(right).Vector;
            var x = measured[2 * i].Vector;
            var y = measured[2 * i + 1].Vector;
            if (a is null || b is null || x is null || y is null)
            {
                continue;
            }
            var ax = SpeakerAcousticProfile.Similarity(a, x);
            var by = SpeakerAcousticProfile.Similarity(b, y);
            if (ax >= .40 && by >= .40 && ax - SpeakerAcousticProfile.Similarity(b, x) >= .10 &&
                by - SpeakerAcousticProfile.Similarity(a, y) >= .10)
            {
                verified[(left, right)] = cut;
            }
        }
    }

    private int Add(long a, long b)
    {
        var range = new KoumoriAnalysisRange(a, b);
        if (probes.TryAdd(range, windows.Count))
        {
            windows.Add(range);
        }
        return probes[range];
    }

    internal int Hole(long a, long b) => probes.GetValueOrDefault(new(a, Math.Min(b, a + 4 * RATE)), -1);

    internal IEnumerable<NemotronInterval> Intersect(long a, long b)
    {
        var lo = 0;
        var hi = parts.Count;
        while (lo < hi)
        {
            var mid = (hi + lo) / 2;
            if (parts[mid].End <= a)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }
        for (var i = lo; i < parts.Count && parts[i].Start < b; i++)
        {
            yield return parts[i];
        }
    }

    internal static byte[] Activity(float[] scores, CancellationToken token)
    {
        const int tracks = NemotronActivity.TRACKS;
        var masks = new byte[scores.Length / tracks];
        for (var ch = 0; ch < tracks; ch++)
        {
            token.ThrowIfCancellationRequested();
            var begin = -1;
            for (var i = 0; i <= masks.Length; i++)
            {
                if (i < masks.Length && scores[i * tracks + ch] >= 0)
                {
                    if (begin < 0)
                    {
                        begin = i;
                    }
                }
                else if (begin >= 0)
                {
                    if (i - begin >= 8)
                    {
                        for (var j = begin; j < i; j++)
                        {
                            masks[j] |= (byte)(1 << ch);
                        }
                    }
                    begin = -1;
                }
            }
        }
        for (var i = 1; i < masks.Length; i++)
        {
            if (masks[i] != 0)
            {
                continue;
            }
            var start = i;
            while (i < masks.Length && masks[i] == 0)
            {
                i++;
            }
            if (i < masks.Length && i - start <= 14 && masks[start - 1] == masks[i])
            {
                masks.AsSpan(start, i - start).Fill(masks[i]);
            }
        }
        return masks;
    }
}
