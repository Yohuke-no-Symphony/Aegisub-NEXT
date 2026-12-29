using static AegiNext.Speech.SpeakerAcousticProfile;

namespace AegiNext.Speech;

public static class SpeakerTurnWindows
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    public const int WIDTH = 8 * RATE / 10;
    public const int BATCH_SIZE = 16;

    // Cover the complete turn, including both ends. Adjacent windows overlap only
    // enough to share the final fraction of a window. Short turns use their own vector.
    internal static int Work(SpeakerInferenceTurn turn)
    {
        var duration = turn.EndSample - turn.StartSample;
        if (turn.IsOverlap || turn.StemFile is not null || duration < RATE / 2 ||
            turn.ReviewReason is not (null or "speaker_identity_uncertain"))
        {
            return 0;
        }
        return duration < 3 * RATE / 2 ? 1 : checked((int)((duration + WIDTH - 1) / WIDTH));
    }

    internal static SpeakerTurnEvidence?[] Measure(IReadOnlyList<SpeakerInferenceTurn> turns,
        IReadOnlyList<AnalyzedSpeaker> speakers, SpeakerVectorSearch search, SpeakerTurnEmbeddings audio,
        Action<int> advance)
    {
        var evidence = new SpeakerTurnEvidence?[turns.Count];
        var batch = new List<(Scan Scan, int Window, float[] Pcm)>(BATCH_SIZE);
        for (var i = 0; i < turns.Count; i++)
        {
            var turn = turns[i];
            var count = Work(turn);
            if (count == 0)
            {
                continue;
            }
            var vector = audio.ForTurn(turn);
            if (vector is null || count == 1)
            {
                if (vector is not null)
                {
                    evidence[i] = new(turn, vector, false, null, []);
                }
                advance(count);
                continue;
            }

            var assigned = turn.ReviewReason is null ? speakers[turn.Speaker].RoleId : null;
            var scan = new Scan(i, turn, assigned, vector, count);
            var pcm = audio.Read(turn.StartSample, checked((int)(turn.EndSample - turn.StartSample)));
            for (var j = 0; j < count; j++)
            {
                var offset = scan.Offset(j);
                var samples = pcm[offset..(offset + WIDTH)];
                scan.Power[j] = samples.Sum(x => (double)x * x) / WIDTH;
                if (scan.Power[j] <= 1e-6)
                {
                    Complete(scan, j, null);
                    advance(1);
                    continue;
                }
                batch.Add((scan, j, samples));
                if (batch.Count == BATCH_SIZE)
                {
                    Flush();
                }
            }
        }
        Flush();
        return evidence;

        void Flush()
        {
            if (batch.Count == 0)
            {
                return;
            }
            var vectors = audio.EmbedWindows(batch.Select(item => item.Pcm).ToArray());
            for (var i = 0; i < batch.Count; i++)
            {
                Complete(batch[i].Scan, batch[i].Window, vectors[i]);
            }
            advance(batch.Count);
            batch.Clear();
        }

        void Complete(Scan scan, int window, float[]? vector)
        {
            scan.Vectors[window] = vector;
            if (--scan.Remaining == 0)
            {
                evidence[scan.Index] = scan.Finish(search);
            }
        }
    }

    // Only incomplete turns survive a batch. Keep the vectors in chronological
    // order even when a silent window completes before an earlier GPU batch.
    private sealed class Scan(int index, SpeakerInferenceTurn turn, Guid? assigned, float[] whole, int count)
    {
        private readonly int duration = checked((int)(turn.EndSample - turn.StartSample));
        internal int Index => index;
        internal int Remaining { get; set; } = count;
        internal float[]?[] Vectors { get; } = new float[count][];
        internal double[] Power { get; } = new double[count];
        internal int Offset(int i) => (int)Math.Round((double)i * (duration - WIDTH) / (Vectors.Length - 1));

        internal SpeakerTurnEvidence Finish(SpeakerVectorSearch search)
        {
            var count = Vectors.Length;
            var boundaries = new List<int> { 0 };
            for (var i = 1; i < count; i++)
            {
                if (IsChange(i, search))
                {
                    boundaries.Add(i);
                }
            }

            var weak = new List<(long, long)>();
            var change = boundaries.Count > 1;
            if (change && assigned is { } role)
            {
                boundaries.Add(count);
                var scores = new List<(int Start, int End, double Score)>();
                for (var i = 1; i < boundaries.Count; i++)
                {
                    var from = boundaries[i - 1];
                    var to = boundaries[i];
                    if (Pool(from, to) is { } part)
                    {
                        scores.Add((Boundary(from), Boundary(to), search.Score(part, role) ?? -1));
                    }
                }
                var strongest = scores.Count == 0 ? -1 : scores.Max(part => part.Score);
                foreach (var part in scores)
                {
                    if (strongest >= .52 && part.Score < .40 && strongest - part.Score >= .22)
                    {
                        weak.Add((turn.StartSample + part.Start, turn.StartSample + part.End));
                    }
                }
            }

            float[]? interior = null;
            if (!change && count >= 3 && duration <= 8 * RATE && Stable(search))
            {
                // Keep up to three central windows, always excluding both edges.
                var trim = Math.Max(1, (count - 2) / 2);
                interior = Pool(trim, count - trim);
            }
            return new(turn, whole, change, interior, weak);
        }

        private int Boundary(int index) => index == 0 ? 0 : index == Vectors.Length ? duration :
            (Offset(index - 1) + Offset(index) + WIDTH) / 2;

        private float[]? Pool(int start, int end) =>
            Center(Vectors[start..end].OfType<float[]>().ToArray());

        private bool Stable(SpeakerVectorSearch search)
        {
            if (Vectors[0] is not { } first || Vectors[^1] is not { } last)
            {
                return false;
            }
            foreach (var role in search.Roles)
            {
                if (Math.Abs((search.Score(first, role) ?? 0) - (search.Score(last, role) ?? 0)) > .16)
                {
                    return false;
                }
            }
            return true;
        }

        private bool IsChange(int right, SpeakerVectorSearch search)
        {
            var left = right - 1;
            if (Vectors[left] is not { } a || Vectors[right] is not { } b ||
                Math.Min(Power[left], Power[right]) <= .004 * Math.Max(Power[left], Power[right]))
            {
                return false;
            }
            var similarity = Similarity(a, b);
            if (similarity > .45)
            {
                return false;
            }

            // A single weak window can be laughter or music. Require coherent
            // neighbours or a clear change of support from the registered voices.
            var stableLeft = left > 0 && Similarity(Vectors[left - 1], a) >= .40;
            var stableRight = right + 1 < Vectors.Length && Similarity(b, Vectors[right + 1]) >= .40;
            if (stableLeft && stableRight && similarity <= .25)
            {
                return true;
            }
            foreach (var role in search.Roles)
            {
                var before = search.Score(a, role) ?? 0;
                var after = search.Score(b, role) ?? 0;
                if (Math.Max(before, after) >= .52 && Math.Min(before, after) < .40 &&
                    Math.Abs(before - after) >= .22 && (stableLeft || stableRight || similarity <= .25))
                {
                    return true;
                }
            }
            return false;
        }
    }

    internal static float[]? Center(IReadOnlyList<float[]> values)
    {
        if (values.Count == 0)
        {
            return null;
        }
        var result = new float[values[0].Length];
        foreach (var vector in values)
        {
            for (var k = 0; k < result.Length; k++)
            {
                result[k] += vector[k];
            }
        }
        return Normalize(result) ? result : null;
    }
}
