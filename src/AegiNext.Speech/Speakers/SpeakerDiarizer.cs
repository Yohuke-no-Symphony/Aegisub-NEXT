using AegiNext.Koumori;

namespace AegiNext.Speech;

internal sealed class SpeakerDiarizer(ISpeakerRuntime runtime)
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    private const int BLOCK_SAMPLES = 180 * RATE;
    internal List<SpeakerAcousticProfile> Profiles { get; } = [];

    internal List<SpeakerInferenceTurn> Analyze(ISpeakerAudioSource wave, Action<long, long> reportProgress)
    {
        var all = new List<SpeakerActivityInterval>();
        reportProgress(0, wave.SampleCount);
        for (long coreStart = 0; coreStart < wave.SampleCount; coreStart += BLOCK_SAMPLES)
        {
            var coreEnd = Math.Min(wave.SampleCount, coreStart + BLOCK_SAMPLES);
            var (windowStart, pcm) = wave.ReadDiarizationWindow(coreStart, coreEnd);
            var detected = runtime.Segment(pcm, (completed, total) =>
            {
                if (completed > 0 && completed <= total)
                {
                    var position = coreStart + (coreEnd - coreStart) * completed / total;
                    reportProgress(Math.Min(position, coreEnd - 1), wave.SampleCount);
                }
            });
            var local = detected.Select(segment => new SpeakerActivityInterval(segment.Speaker,
                    Math.Clamp(windowStart + segment.StartSample, coreStart, coreEnd),
                    Math.Clamp(windowStart + segment.EndSample, coreStart, coreEnd), segment.Confidence))
                .Where(value => value.EndSample > value.StartSample).ToArray();
            var spans = SpeakerActivityMap.Split(local);
            foreach (var group in local.GroupBy(value => value.Speaker))
            {
                var evidence = GetEvidence(wave, group.Key, spans, group);
                Profiles.Add(evidence);
                all.AddRange(group.Select(value => value with { Speaker = evidence.Index }));
            }

            reportProgress(coreEnd, wave.SampleCount);
        }
        return SpeakerActivityMap.Split(all);
    }

    private SpeakerAcousticProfile GetEvidence(ISpeakerAudioSource wave, int speaker, List<SpeakerInferenceTurn> turns,
        IGrouping<int, SpeakerActivityInterval> intervals)
    {
        var local = new SpeakerAcousticProfile(Profiles.Count);
        var candidates = turns.Where(turn => turn.Speaker == speaker && !turn.IsOverlap && turn.EndSample - turn.StartSample >= RATE)
            .OrderByDescending(turn => turn.EndSample - turn.StartSample).Take(5);
        foreach (var turn in candidates)
        {
            var length = (int)Math.Min(8 * RATE, turn.EndSample - turn.StartSample - 2 * (RATE / 10));
            var sample = wave.Read(turn.StartSample + (turn.EndSample - turn.StartSample - length) / 2, length);
            var vector = Embed(sample);
            if (vector is null)
            {
                continue;
            }
            var confidence = intervals.Where(value => value.StartSample < turn.EndSample && value.EndSample > turn.StartSample)
                .Max(value => value.Confidence);
            if (length >= 3 * RATE && local.CleanReference is null && (confidence >= 0.15 ||
                SpeakerAcousticProfile.Similarity(local.Embedding, vector) >= 0.65 ||
                (length >= 6 * RATE && SpeakerAcousticProfile.Similarity(Embed(sample[..(3 * RATE)]), Embed(sample[^(3 * RATE)..])) >= 0.65)))
            {
                local.CleanReference = sample;
            }
            local.Observe(vector, length, turn.StartSample + (turn.EndSample - turn.StartSample - length) / 2);
        }
        return local;
    }

    internal int[] AnalyzeSentences(SpeakerTurnEmbeddings audio, long sampleCount, IReadOnlyList<KoumoriAnalysisRange> ranges,
        Action<long, long> progress)
    {
        var ids = new int[ranges.Count];
        Array.Fill(ids, -1);
        for (var index = 0; index < ranges.Count; index++)
        {
            progress(index, ranges.Count);
            var range = ranges[index];
            var start = Math.Max(0, range.StartSample);
            var end = Math.Min(sampleCount, range.EndSample);
            if (end - start < RATE / 2)
            {
                continue;
            }

            var profile = new SpeakerAcousticProfile(Profiles.Count) { IsSentence = true };
            for (var from = start; from < end; from += 8 * RATE)
            {
                var length = (int)Math.Min(end - from, 8 * RATE);
                if (audio.ForRange(from, length) is { } vector)
                {
                    profile.Observe(vector, length, from);
                }
            }
            if (profile.Embedding is not null)
            {
                ids[index] = profile.Index;
                Profiles.Add(profile);
            }
        }
        progress(ranges.Count, ranges.Count);
        return ids;
    }

    internal float[]? Embed(float[] samples) => runtime.Embed(samples);

    internal static bool HasSignal(float[] samples) => samples.Length > 0 &&
        samples.Sum(sample => (double)sample * sample) / samples.Length > 1e-6;

    internal IEnumerable<(int Start, int End)> DetectSpeech(float[] samples)
    {
        var speech = runtime.Segment(samples, null).Select(value => (
                Start: Math.Clamp((int)value.StartSample, 0, samples.Length),
                End: Math.Clamp((int)value.EndSample, 0, samples.Length)))
            .Where(value => value.End > value.Start).OrderBy(value => value.Start);
        var start = -1;
        var end = 0;
        foreach (var interval in speech)
        {
            if (start >= 0 && end < interval.Start)
            {
                yield return (start, end);
                start = -1;
            }
            if (start < 0)
            {
                start = interval.Start;
            }
            end = Math.Max(end, interval.End);
        }
        if (start >= 0)
        {
            yield return (start, end);
        }
    }
}
