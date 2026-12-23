namespace AegiNext.Speech;

internal static class TargetSpeakerExtraction
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    private const int BLOCK = 45 * RATE;
    private const int CONTEXT = 2 * RATE;

    internal static SpeakerInferenceOutput Analyze(IReadOnlyList<Guid> targetIds, SpeakerVoiceIndex library,
        List<SpeakerInferenceTurn> mixtureTurns, ISpeakerAudioSource mixture, SpeakerDiarizer diarizer, IVoxLockRuntime voxLock,
        string directory, Action<long, long> reportProgress)
    {
        var speakers = new List<AnalyzedSpeaker>();
        var turns = new List<SpeakerInferenceTurn>();
        var roles = targetIds.Distinct().ToArray();
        var blocksPerRole = (mixture.SampleCount + BLOCK - 1) / BLOCK;
        var totalBlocks = blocksPerRole * roles.Length;
        reportProgress(0, totalBlocks);
        foreach (var roleId in roles)
        {
            var reference = library.Reference(roleId)
                ?? throw new InvalidDataException("A selected role has no usable VoxLock voice sample.");
            if (!voxLock.Enroll(reference.Samples))
            {
                throw new InvalidDataException("VoxLock could not enroll the selected voice sample.");
            }
            var index = speakers.Count;
            var evidence = new SpeakerAcousticProfile(index);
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
                    if (embedding is null || !SpeakerStemVerifier.HasVoice(voice, original.AsSpan(speech.Start, voice.Length)))
                    {
                        continue;
                    }
                    var candidates = library.Search.TopTwo(embedding);
                    var score = candidates[0].Score;
                    var rival = candidates.Length > 1 ? candidates[1].Score : -1;
                    if (score < SpeakerRecognitionPolicy.STEM_MINIMUM || candidates[0].RoleId != roleId)
                    {
                        continue;
                    }
                    var sourceStart = start + from;
                    var sourceEnd = start + to;
                    var overlap = mixtureTurns.Any(turn => turn.IsOverlap && turn.StartSample < sourceEnd && turn.EndSample > sourceStart);
                    if (!SpeakerStemVerifier.Verified(score, rival))
                    {
                        turns.Add(new(index, sourceStart, sourceEnd, overlap, "target_voice_unverified"));
                        continue;
                    }
                    var filename = $"target-{index}-{turns.Count}.wav";
                    SpeakerWaveFile.Write(Path.Combine(directory, filename), isolated.AsSpan(from, to - from));
                    turns.Add(new(index, sourceStart, sourceEnd, overlap, "target_extraction_review", filename));
                    evidence.Observe(embedding, to - from);
                }
            }
            var ranked = library.Rank(evidence.Embedding, out var samples);
            speakers.Add(new(SpeakerInferencePipeline.SpeakerId(index), roleId, reference.Reference.Name,
                ranked.FirstOrDefault(candidate => candidate.RoleId == roleId)?.Score ?? library.Search.Score(evidence.Embedding, roleId))
            {
                IdentitySource = "target",
                Candidates = ranked,
                SampleEvidence = samples,
                EvidenceCount = evidence.Observations.Count,
                EvidenceSamples = evidence.EvidenceSamples
            });
        }
        SpeakerStemVerifier.RejectDuplicates(turns, directory);
        var detectedOverlap = SpeakerActivityMap.Split(turns.Where(turn => turn.StemFile is not null)
            .Select(turn => new SpeakerActivityInterval(turn.Speaker, turn.StartSample, turn.EndSample, 1)).ToArray())
            .Where(turn => turn.IsOverlap).ToLookup(turn => turn.Speaker);
        var tagged = turns.Select(turn => turn with { IsOverlap = turn.IsOverlap || detectedOverlap[turn.Speaker]
            .Any(region => region.StartSample < turn.EndSample && region.EndSample > turn.StartSample) }).ToArray();
        reportProgress(totalBlocks, totalBlocks);
        return new(speakers, tagged);
    }
}
