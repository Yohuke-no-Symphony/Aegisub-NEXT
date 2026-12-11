using System.Runtime.ExceptionServices;
using SherpaOnnx;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerDiarizer(string segmentation, string embedding) : IDisposable
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    private const int BLOCK_SAMPLES = 180 * RATE;
    private const int CONTEXT_SAMPLES = 4 * RATE;
    private readonly OfflineSpeakerDiarization diarizer = Create(segmentation, embedding);
    private readonly SpeakerEmbeddingExtractor extractor = new(new() { Model = embedding, NumThreads = 2 });
    internal List<SpeakerAcousticProfile> Profiles { get; } = [];

    internal List<SpeakerInferenceTurn> Analyze(SpeakerWaveFile wave, Action<long, long> reportProgress)
    {
        var all = new List<SpeakerActivityInterval>();
        reportProgress(0, wave.SampleCount);
        for (long coreStart = 0; coreStart < wave.SampleCount; coreStart += BLOCK_SAMPLES)
        {
            var coreEnd = Math.Min(wave.SampleCount, coreStart + BLOCK_SAMPLES);
            var windowStart = Math.Max(0, coreStart - CONTEXT_SAMPLES);
            var windowEnd = Math.Min(wave.SampleCount, coreEnd + CONTEXT_SAMPLES);
            var pcm = wave.Read(windowStart, checked((int)(windowEnd - windowStart)));
            var detected = ProcessBlock(pcm, coreStart, coreEnd, wave.SampleCount, reportProgress);
            var local = detected.Select(segment => new SpeakerActivityInterval(segment.Speaker,
                    Math.Clamp(windowStart + (long)Math.Round(segment.Start * RATE), coreStart, coreEnd),
                    Math.Clamp(windowStart + (long)Math.Round(segment.End * RATE), coreStart, coreEnd), segment.Confidence))
                .Where(value => value.EndSample > value.StartSample).ToArray();
            var spans = SpeakerActivityMap.Split(local);
            var occupied = new HashSet<int>();
            var available = Profiles.ToArray();
            foreach (var group in local.GroupBy(value => value.Speaker))
            {
                var evidence = GetEvidence(wave, group.Key, spans, group);
                var matches = available.Where(profile => !occupied.Contains(profile.Index))
                    .Select(profile => (Profile: profile, Score: SpeakerAcousticProfile.Similarity(profile.Embedding, evidence.Embedding)))
                    .OrderByDescending(value => value.Score).Take(2).ToArray();
                SpeakerAcousticProfile global;
                if (matches.Length > 0 && matches[0].Score >= 0.65 &&
                    (matches.Length == 1 || matches[0].Score - matches[1].Score >= 0.08))
                {
                    global = matches[0].Profile;
                }
                else
                {
                    global = new(Profiles.Count);
                    Profiles.Add(global);
                }
                occupied.Add(global.Index);
                global.Observe(evidence.Embedding);
                global.CleanReference ??= evidence.CleanReference;
                all.AddRange(group.Select(value => value with { Speaker = global.Index }));
            }

            reportProgress(coreEnd, wave.SampleCount);
        }
        return SpeakerActivityMap.Split(all);
    }

    private OfflineSpeakerDiarizationSegment[] ProcessBlock(float[] pcm, long coreStart, long coreEnd, long totalSamples,
        Action<long, long> reportProgress)
    {
        ExceptionDispatchInfo? progressError = null;
        var result = diarizer.ProcessWithCallback(pcm, ReportChunk, IntPtr.Zero);
        progressError?.Throw();
        return result;

        int ReportChunk(int completedChunks, int totalChunks, IntPtr _)
        {
            if (progressError is null && completedChunks > 0 && completedChunks <= totalChunks)
            {
                try
                {
                    var position = coreStart + (coreEnd - coreStart) * completedChunks / totalChunks;
                    reportProgress(Math.Min(position, coreEnd - 1), totalSamples);
                }
                catch (Exception error)
                {
                    progressError = ExceptionDispatchInfo.Capture(error);
                }
            }

            // Sherpa reports progress here. The parent process handles cancellation.
            return 0;
        }
    }

    private SpeakerAcousticProfile GetEvidence(SpeakerWaveFile wave, int speaker, List<SpeakerInferenceTurn> turns,
        IEnumerable<SpeakerActivityInterval> intervals)
    {
        var local = new SpeakerAcousticProfile(speaker);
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
            local.Observe(vector);
        }
        return local;
    }

    internal float[]? Embed(float[] samples)
    {
        if (samples.Length < RATE / 2 || !HasSignal(samples))
        {
            return null;
        }
        using var stream = extractor.CreateStream();
        stream.AcceptWaveform(RATE, samples);
        stream.InputFinished();
        if (!extractor.IsReady(stream))
        {
            return null;
        }
        var value = extractor.Compute(stream);
        return SpeakerAcousticProfile.Normalize(value) ? value : null;
    }

    internal static bool HasSignal(float[] samples) => samples.Length > 0 &&
        samples.Sum(sample => (double)sample * sample) / samples.Length > 1e-6;

    internal IEnumerable<(int Start, int End)> DetectSpeech(float[] samples)
    {
        var speech = diarizer.Process(samples).Select(value => (
                Start: Math.Clamp((int)Math.Round(value.Start * RATE), 0, samples.Length),
                End: Math.Clamp((int)Math.Round(value.End * RATE), 0, samples.Length)))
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

    private static OfflineSpeakerDiarization Create(string segmentation, string embedding)
    {
        var config = new OfflineSpeakerDiarizationConfig();
        config.Segmentation.Pyannote.Model = segmentation;
        config.Segmentation.NumThreads = 2;
        config.Embedding.Model = embedding;
        config.Embedding.NumThreads = 2;
        config.Clustering.ComputeConfidence = 1;
        return new(config);
    }

    public void Dispose()
    {
        extractor.Dispose();
        diarizer.Dispose();
    }
}
