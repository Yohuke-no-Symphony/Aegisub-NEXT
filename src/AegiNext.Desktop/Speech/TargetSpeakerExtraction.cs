namespace AegiNext.Desktop.Speech;

internal static class TargetSpeakerExtraction
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    private const int BLOCK = 45 * RATE;
    private const int CONTEXT = 2 * RATE;

    internal static SpeakerInferenceOutput Analyze(IReadOnlyList<Guid> targetIds, List<SpeakerEnrollment> library,
        List<SpeakerInferenceTurn> mixtureTurns, SpeakerWaveFile mixture, SpeakerDiarizer diarizer, SpeakerVoxLock voxLock,
        Action<long, long> reportProgress)
    {
        var speakers = new List<AnalyzedSpeaker>();
        var turns = new List<SpeakerInferenceTurn>();
        var roles = targetIds.Distinct().ToArray();
        var blocksPerRole = (mixture.SampleCount + BLOCK - 1) / BLOCK;
        var totalBlocks = blocksPerRole * roles.Length;
        reportProgress(0, totalBlocks);
        foreach (var roleId in roles)
        {
            var choices = library.Where(value => value.Reference.RoleId == roleId).ToArray();
            if (choices.Length == 0)
            {
                throw new InvalidDataException("A selected role has no usable voice sample.");
            }
            var reference = choices.MaxBy(value => choices.Average(other => SpeakerAcousticProfile.Similarity(value.Embedding, other.Embedding)))!;
            if (!voxLock.Enroll(reference.Samples))
            {
                throw new InvalidDataException("VoxLock could not enroll the selected voice sample.");
            }
            var index = speakers.Count;
            var scores = new List<double>();
            for (long coreStart = 0; coreStart < mixture.SampleCount; coreStart += BLOCK)
            {
                reportProgress(index * blocksPerRole + coreStart / BLOCK, totalBlocks);
                var coreEnd = Math.Min(mixture.SampleCount, coreStart + BLOCK);
                var start = Math.Max(0, coreStart - CONTEXT);
                var end = Math.Min(mixture.SampleCount, coreEnd + CONTEXT);
                var original = mixture.Read(start, checked((int)(end - start)));
                if (!SpeakerDiarizer.HasSignal(original))
                {
                    continue;
                }
                var isolated = voxLock.Isolate(original);
                if (!SpeakerDiarizer.HasSignal(isolated))
                {
                    continue;
                }
                foreach (var speech in diarizer.DetectSpeech(isolated))
                {
                    var from = Math.Max(speech.Start, checked((int)(coreStart - start)));
                    var to = Math.Min(speech.End, checked((int)(coreEnd - start)));
                    if (to <= from)
                    {
                        continue;
                    }
                    var voice = isolated[speech.Start..speech.End];
                    var embedding = diarizer.Embed(voice);
                    if (embedding is null || Energy(voice) < 1e-3 * Energy(original.AsSpan(speech.Start, voice.Length)))
                    {
                        continue;
                    }
                    var score = choices.Max(value => SpeakerAcousticProfile.Similarity(value.Embedding, embedding));
                    var rival = library.Where(value => value.Reference.RoleId != roleId)
                        .Select(value => SpeakerAcousticProfile.Similarity(value.Embedding, embedding)).DefaultIfEmpty(-1).Max();
                    if (score < 0.35 || rival >= score)
                    {
                        continue;
                    }
                    var sourceStart = start + from;
                    var sourceEnd = start + to;
                    var overlap = mixtureTurns.Any(turn => turn.IsOverlap && turn.StartSample < sourceEnd && turn.EndSample > sourceStart);
                    if (score < 0.55 || score - rival < 0.08)
                    {
                        turns.Add(new(index, sourceStart, sourceEnd, overlap, "target_voice_unverified"));
                        continue;
                    }
                    var filename = $"target-{index}-{turns.Count}.wav";
                    SpeakerWaveFile.Write(filename, isolated.AsSpan(from, to - from));
                    turns.Add(new(index, sourceStart, sourceEnd, overlap, "target_extraction_review", filename));
                    scores.Add(score);
                }
            }
            speakers.Add(new(SpeakerInferenceWorker.SpeakerId(index), roleId, reference.Reference.Name, scores.Count == 0 ? null : scores.Average()));
        }
        var detectedOverlap = SpeakerActivityMap.Split(turns.Where(turn => turn.StemFile is not null)
            .Select(turn => new SpeakerActivityInterval(turn.Speaker, turn.StartSample, turn.EndSample, 1)).ToArray())
            .Where(turn => turn.IsOverlap).ToLookup(turn => turn.Speaker);
        var tagged = turns.Select(turn => turn with { IsOverlap = turn.IsOverlap || detectedOverlap[turn.Speaker]
            .Any(region => region.StartSample < turn.EndSample && region.EndSample > turn.StartSample) }).ToArray();
        reportProgress(totalBlocks, totalBlocks);
        return new(speakers, tagged);
    }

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
