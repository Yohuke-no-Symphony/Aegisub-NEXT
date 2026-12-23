namespace AegiNext.Speech;

public static class SpeakerStemVerifier
{
    private const double MAX_CORRELATION = 0.95;
    private const double MINIMUM_ENERGY_RATIO = 1e-3;

    public static void RejectDuplicates(List<SpeakerInferenceTurn> turns, string directory)
    {
        var rejected = new HashSet<int>();
        var active = new List<int>();
        foreach (var i in Enumerable.Range(0, turns.Count).Where(i => turns[i].StemFile is not null).OrderBy(i => turns[i].StartSample))
        {
            var turn = turns[i];
            active.RemoveAll(index => turns[index].EndSample <= turn.StartSample);
            foreach (var j in active)
            {
                var other = turns[j];
                if (turn.Speaker == other.Speaker)
                {
                    continue;
                }

                var count = checked((int)(Math.Min(turn.EndSample, other.EndSample) - turn.StartSample));
                var current = new SpeakerWaveFile(Path.Combine(directory, turn.StemFile!)).Read(0, count);
                var previous = new SpeakerWaveFile(Path.Combine(directory, other.StemFile!)).Read(turn.StartSample - other.StartSample, count);
                if (AreDuplicates(current, previous))
                {
                    rejected.Add(i);
                    rejected.Add(j);
                }
            }
            active.Add(i);
        }

        foreach (var i in rejected)
        {
            File.Delete(Path.Combine(directory, turns[i].StemFile!));
            turns[i] = turns[i] with { StemFile = null, ReviewReason = "target_voice_unverified" };
        }
    }

    public static bool AreDuplicates(ReadOnlySpan<float> first, ReadOnlySpan<float> second)
    {
        var count = Math.Min(first.Length, second.Length);
        double dot = 0;
        double left = 0;
        double right = 0;
        for (var index = 0; index < count; index++)
        {
            dot += (double)first[index] * second[index];
            left += (double)first[index] * first[index];
            right += (double)second[index] * second[index];
        }
        return left > 0 && right > 0 && Math.Abs(dot) >= MAX_CORRELATION * Math.Sqrt(left * right);
    }

    public static bool HasVoice(float[] stem, ReadOnlySpan<float> mixture) =>
        SpeakerDiarizer.HasSignal(stem) && Energy(stem) >= MINIMUM_ENERGY_RATIO * Energy(mixture);

    public static bool Verified(double score, double rival) =>
        score >= SpeakerRecognitionPolicy.STEM_MATCH && score - rival >= SpeakerRecognitionPolicy.STEM_MARGIN;

    private static double Energy(ReadOnlySpan<float> samples)
    {
        double sum = 0;
        foreach (var sample in samples)
        {
            sum += (double)sample * sample;
        }
        return sum;
    }
}
