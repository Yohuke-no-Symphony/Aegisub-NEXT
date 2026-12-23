namespace AegiNext.Speech;

internal sealed class SpeakerMixtureAnalysis(ISpeakerAudioSource wave, SpeakerDiarizer diarizer, SpeakerVoiceIndex library,
    IVoxLockRuntime? voxLock, string directory)
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    private const int CONTEXT = 2 * RATE;

    internal void Verify(List<SpeakerInferenceTurn> turns, List<AnalyzedSpeaker> speakers, Action<long, long> progress)
    {
        var count = turns.Count;
        progress(0, count);
        for (var index = 0; index < count; index++)
        {
            var turn = turns[index];
            var speaker = speakers[turn.Speaker];
            var profile = diarizer.Profiles[turn.Speaker];
            if (turn.IsOverlap)
            {
                turns[index] = VerifyOverlap(turn, index, speaker, profile);
            }
            else
            {
                turns[index] = VerifySolo(turn, index, speaker, turns, speakers);
            }
            progress(index + 1, count);
        }
        SpeakerStemVerifier.RejectDuplicates(turns, directory);
    }

    private SpeakerInferenceTurn VerifySolo(SpeakerInferenceTurn turn, int index, AnalyzedSpeaker speaker,
        List<SpeakerInferenceTurn> turns, List<AnalyzedSpeaker> speakers)
    {
        var pending = speaker.SuggestedSpeakerId.HasValue || speaker.EvidenceSamples < SpeakerRecognitionPolicy.MINIMUM_EVIDENCE;
        var result = pending ? turn with { ReviewReason = "speaker_identity_uncertain" } : turn;
        if (library.Count == 0 || turn.EndSample - turn.StartSample < RATE)
        {
            return result;
        }

        var length = (int)Math.Min(8 * RATE, turn.EndSample - turn.StartSample);
        var excerpt = wave.Read(turn.StartSample + (turn.EndSample - turn.StartSample - length) / 2, length);
        var ranked = library.Rank(diarizer.Embed(excerpt));
        result = result with { LocalCandidates = ranked };
        if (ranked.Length == 0 || ranked[0].Score < library.Policy.Suggestion)
        {
            return result;
        }

        var expected = speaker.RoleId ?? speaker.SuggestedSpeakerId;
        var competing = ranked.Length > 1 && ranked[0].Score - ranked[1].Score < SpeakerRecognitionPolicy.ROLE_MARGIN;
        if (!competing && expected == ranked[0].RoleId)
        {
            return result;
        }
        var target = expected ?? ranked[0].RoleId;
        result = result with
        {
            ReviewReason = "speaker_identity_uncertain",
            SuggestedSpeakerId = competing ? target : ranked[0].RoleId
        };
        if (voxLock is null || ranked.Length < 2)
        {
            return result;
        }

        var rival = ranked.First(candidate => candidate.RoleId != target);
        var primary = library.Reference(target);
        var other = library.Reference(rival.RoleId);
        if (primary is null || other is null)
        {
            return result;
        }

        var main = Isolate(turn, primary.Samples);
        var alternative = Isolate(turn, other.Samples);
        if (main is not null && alternative is not null && SpeakerStemVerifier.AreDuplicates(main, alternative))
        {
            return result with { ReviewReason = "target_voice_unverified" };
        }

        var first = VerifyStem(main, target);
        var second = VerifyStem(alternative, rival.RoleId);
        if (first.Length == 0)
        {
            if (second.Length == 0)
            {
                return result with { ReviewReason = "target_voice_unverified" };
            }
            return Save(result with { SuggestedSpeakerId = rival.RoleId, LocalCandidates = second }, alternative!, index);
        }

        result = result with { SuggestedSpeakerId = target, LocalCandidates = first };
        if (second.Length != 0)
        {
            var extra = speakers.Count;
            speakers.Add(new(SpeakerInferencePipeline.SpeakerId(extra), null, $"S{extra + 1}", second[0].Score)
            {
                IdentityIndex = extra,
                SuggestedSpeakerId = rival.RoleId,
                Candidates = second,
                EvidenceCount = 1,
                EvidenceSamples = turn.EndSample - turn.StartSample
            });
            result = result with { IsOverlap = true, ReviewReason = "overlap_review" };
            turns.Add(Save(result with { Speaker = extra, SuggestedSpeakerId = rival.RoleId, LocalCandidates = second },
                alternative!, turns.Count));
        }
        return Save(result, main!, index);
    }

    private SpeakerInferenceTurn VerifyOverlap(SpeakerInferenceTurn turn, int index, AnalyzedSpeaker speaker, SpeakerAcousticProfile profile)
    {
        if (voxLock is null)
        {
            return turn with { ReviewReason = "extraction_model_unavailable" };
        }
        var role = speaker.RoleId ?? speaker.SuggestedSpeakerId;
        var reference = role is { } id ? library.Reference(id)?.Samples : profile.CleanReference;
        if (reference is null)
        {
            return turn with { ReviewReason = "speaker_reference_unavailable" };
        }

        var stem = Isolate(turn, reference);
        var candidates = role is { } target ? VerifyStem(stem, target) : [];
        if (stem is null || (role.HasValue ? candidates.Length == 0 :
            SpeakerAcousticProfile.Similarity(diarizer.Embed(stem), profile.Embedding) < SpeakerRecognitionPolicy.STEM_MATCH))
        {
            return turn with { ReviewReason = "target_voice_unverified" };
        }
        return Save(turn with { ReviewReason = "overlap_review", LocalCandidates = candidates }, stem, index);
    }

    private SpeakerMatchCandidate[] VerifyStem(float[]? stem, Guid target)
    {
        if (stem is null)
        {
            return [];
        }
        var vector = diarizer.Embed(stem);
        var candidates = library.Search.TopTwo(vector);
        return candidates.Length != 0 && candidates[0].RoleId == target &&
            SpeakerStemVerifier.Verified(candidates[0].Score, candidates.Length > 1 ? candidates[1].Score : -1)
            ? library.Verify(vector, candidates) : [];
    }

    private float[]? Isolate(SpeakerInferenceTurn turn, float[] reference)
    {
        if (voxLock is null || !voxLock.Enroll(reference))
        {
            return null;
        }
        var start = Math.Max(0, turn.StartSample - CONTEXT);
        var end = Math.Min(wave.SampleCount, turn.EndSample + CONTEXT);
        var mix = wave.Read(start, checked((int)(end - start)));
        var from = checked((int)(turn.StartSample - start));
        var to = checked((int)(turn.EndSample - start));
        var stem = voxLock.Isolate(mix)[from..to];
        return SpeakerStemVerifier.HasVoice(stem, mix.AsSpan(from, to - from)) ? stem : null;
    }

    private SpeakerInferenceTurn Save(SpeakerInferenceTurn turn, float[] stem, int index)
    {
        var filename = $"isolated-{index}.wav";
        SpeakerWaveFile.Write(Path.Combine(directory, filename), stem);
        return turn with { StemFile = filename };
    }
}
