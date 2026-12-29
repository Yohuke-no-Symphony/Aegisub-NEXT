using static AegiNext.Speech.SpeakerAcousticProfile;

namespace AegiNext.Speech;

public sealed record NemotronTarget(int Turn, long Start, long End, int[] References, bool AuditionOnly = false);
public sealed record NemotronExtractionPlan(NemotronReference[] Voices, NemotronTarget[] Targets)
{
    private const int RATE = NemotronPlan.RATE;

    internal static NemotronExtractionPlan Create(NemotronPlan plan, NemotronIdentities identities,
        SpeakerVoiceIndex library, AnalyzedSpeaker[] speakers, SpeakerAnalysisTurn[] turns, CancellationToken token)
    {
        return Create(NemotronMixturePlan.Create(plan, identities, library, speakers, turns, token), speakers, turns);
    }

    internal static NemotronExtractionPlan Create(NemotronMixturePlan plan, AnalyzedSpeaker[] speakers,
        SpeakerAnalysisTurn[] turns)
    {
        var targets = new List<NemotronTarget>();
        // Audition one contiguous intersection per target. Never join a
        // different mixture or give the outer speaker to the nested cue.
        foreach (var group in plan.Windows.Where(w => (w.Target.HasValue || w.Turns.Length == 1) && w.Activity >= .5 &&
            w.End - w.Start >= RATE / 2 && w.End - w.Start <= 12 * RATE).GroupBy(w => w.Target ?? w.Turns[0]))
        {
            var turn = turns[group.Key];
            if (turn.ReviewReason != "speaker_overlap")
            {
                continue;
            }
            var window = group.OrderByDescending(w => w.Target.HasValue).ThenByDescending(w => w.End - w.Start).First();
            var ranking = turn.OverlapEvidence.FirstOrDefault(e => e.Start == window.Start && e.End == window.End);
            var ranked = window.References.Skip(window.Known).Where(i =>
                    (!turn.SuggestedSpeakerId.HasValue || plan.Voices[i].Role == turn.SuggestedSpeakerId) &&
                    (!speakers[group.Key].IdentityIndex.HasValue || plan.Voices[i].Matches(speakers[group.Key])))
                .Select(i => (Index: i, Score: ranking?.Candidates.FirstOrDefault(c =>
                    c.Role == plan.Voices[i].Role && c.Group == plan.Voices[i].Group)))
                .OrderByDescending(x => x.Score?.Sond ?? 0).ToArray();
            // Keep the strongest activity candidate. Let a strong CAM++ match
            // compete for the second audition, with no extra extraction pass.
            var candidates = ranked.Take(2).Select(x => x.Index).ToArray();
            if (ranked.Length > 2 && ranked.MaxBy(x => x.Score?.Cam ?? -1) is { Score.Cam: >= .55 } match &&
                match.Index != candidates[0])
            {
                candidates[1] = match.Index;
            }
            if (candidates.Length != 0)
            {
                targets.Add(new(group.Key, window.Start, window.End, candidates, ranking?.UniqueTarget != true && (ranking is not null || !window.Target.HasValue)));
            }
        }
        return new(plan.Voices, targets.ToArray());
    }

    internal List<SpeakerInferenceTurn> Extract(ISpeakerAudioSource source, IVoxLockRuntime isolation,
        ISpeakerRuntime encoder, string directory, Action<long, long> report)
    {
        var output = new List<SpeakerInferenceTurn>();
        var audio = new Dictionary<int, float[]>();
        var total = Targets.Sum(t => t.References.Length);
        var done = 0;
        report(0, total);
        foreach (var t in Targets)
        {
            var length = checked((int)(t.End - t.Start));
            var mix = source.Read(t.Start, length);
            var original = mix.AsSpan();
            var verified = new List<(int Index, float[] Samples)>();
            foreach (var index in t.References)
            {
                var voice = Voices[index];
                if (!audio.TryGetValue(index, out var reference))
                {
                    reference = voice.Read(source);
                    audio.Add(index, reference);
                }
                if (isolation.Enroll(reference))
                {
                    var stem = isolation.Isolate(mix);
                    if (SpeakerStemVerifier.HasVoice(stem, original) && !SpeakerStemVerifier.AreDuplicates(stem, original) &&
                        encoder.Embed(stem) is { } vector)
                    {
                        // Compare identities symmetrically, even if the closest
                        // reference by time was a different mode of the singer.
                        var score = Voices.Where(v => v.Person == voice.Person).Max(v => Similarity(vector, v.Center));
                        var rival = Voices.Where(v => v.Person != voice.Person).Select(v => Similarity(vector, v.Center))
                            .DefaultIfEmpty(-1).Max();
                        if (SpeakerStemVerifier.Verified(score, rival))
                        {
                            verified.Add((index, stem));
                        }
                    }
                }
                report(++done, total);
            }
            // Two valid stems prove activity, not which speaker owns this cue.
            if (verified.Count != 1)
            {
                continue;
            }
            var (selected, samples) = verified[0];
            var file = $"nemotron-{t.Turn}.wav";
            SpeakerWaveFile.Write(Path.Combine(directory, file), samples);
            output.Add(new(t.Turn, t.Start, t.End, true, "speaker_overlap", file) { ExtractedReference = selected });
        }
        SpeakerStemVerifier.RejectDuplicates(output, directory);
        return output;
    }

    internal void Apply(string directory, IReadOnlyList<SpeakerInferenceTurn> stems,
        AnalyzedSpeaker[] speakers, SpeakerAnalysisTurn[] turns)
    {
        var candidates = stems.Where(t => t.StemFile is not null && t.ExtractedReference.HasValue).ToArray();
        foreach (var stem in candidates)
        {
            var i = stem.Speaker;
            var turn = turns[i];
            var reference = Voices[stem.ExtractedReference!.Value];
            var target = Targets.SingleOrDefault(t => t.Turn == i && t.Start == stem.StartSample &&
                t.End == stem.EndSample && t.References.Contains(stem.ExtractedReference.Value));
            if (target is null || turn.StartSample > stem.StartSample || turn.EndSample < stem.EndSample ||
                !turn.IsOverlap || turn.ReviewReason != "speaker_overlap" ||
                turn.SuggestedSpeakerId is { } previous && previous != reference.Role ||
                candidates.Any(other => other.Speaker != i && other.ExtractedReference is { } otherIndex &&
                    Voices[otherIndex].Person == reference.Person &&
                    other.StartSample < stem.EndSample && stem.StartSample < other.EndSample))
            {
                continue;
            }
            // Isolated playback is limited to the scored intersection. The
            // subtitle and original-audio playback retain the full cue.
            if (!target.AuditionOnly)
            {
                speakers[i] = speakers[i] with
                {
                    SuggestedSpeakerId = reference.Role, IdentityIndex = reference.Group,
                    IdentitySource = reference.Group.HasValue ? "anonymous" : "unassigned"
                };
            }
            turns[i] = turn with
            {
                SuggestedSpeakerId = target.AuditionOnly ? turn.SuggestedSpeakerId : reference.Role,
                IsolatedAudioPath = Path.Combine(directory, stem.StemFile!),
                StemStartSample = stem.StartSample, StemEndSample = stem.EndSample
            };
        }
    }
}
