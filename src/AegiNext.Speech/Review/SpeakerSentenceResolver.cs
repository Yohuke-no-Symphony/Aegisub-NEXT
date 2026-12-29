namespace AegiNext.Speech;

internal sealed class SpeakerSentenceResolver(IReadOnlyList<AnalyzedSpeaker>? speakers, bool targeted)
{
    internal AnalyzedSpeaker? Profile(int speaker) =>
        speakers is not null && speaker >= 0 && speaker < speakers.Count ? speakers[speaker] : null;

    internal bool SameVoice(int first, int second)
    {
        if (first == second)
        {
            return true;
        }

        var a = Profile(first);
        var b = Profile(second);
        if (a?.RoleId is { } role)
        {
            return role == b?.RoleId;
        }
        return b?.RoleId is null && a?.IdentityIndex is { } identity && identity == b?.IdentityIndex;
    }

    internal void Resolve(List<SpeakerAlignedSpan> output, SpeakerAlignedSpan slot, int sentence,
        List<SpeakerInferenceTurn> activity)
    {
        var start = slot.Start;
        var end = slot.End;
        var indices = slot.CandidateIndices;
        if (targeted)
        {
            foreach (var turn in activity)
            {
                AddClipped(turn, "target_activity");
            }
            return;
        }

        var voice = Profile(sentence);
        var whole = voice is null ? null : new SpeakerInferenceTurn(sentence, start, end, false)
        {
            LocalCandidates = voice.Candidates,
            SuggestedSpeakerId = voice.SuggestedSpeakerId
        };
        if (activity.Count == 0)
        {
            output.Add(new(start, end, whole, "koumori_only", indices));
            return;
        }

        if (IsDuplicateOverlap(activity))
        {
            activity.RemoveAll(turn => turn.IsOverlap);
        }

        if (activity.Any(turn => turn.IsOverlap || turn.StemFile is not null || turn.PreserveReview))
        {
            var cursor = start;
            foreach (var turn in activity)
            {
                if (turn.StartSample - cursor >= SpeakerTimingAlignment.SHORT_SAMPLES)
                {
                    AddGap(cursor, turn.StartSample);
                }
                if (!turn.IsOverlap && turn.StemFile is null && !turn.PreserveReview && voice?.RoleId is { } known &&
                    turn.ReviewReason is null or "speaker_identity_uncertain" &&
                    Profile(turn.Speaker) is { RoleId: null } group &&
                    (turn.SuggestedSpeakerId ?? group.SuggestedSpeakerId) == known &&
                    turn.LocalCandidates.FirstOrDefault()?.RoleId == known && Length(turn, start, end) * 2 > slot.Duration)
                {
                    output.Add(new(Math.Max(turn.StartSample, start), Math.Min(turn.EndSample, end), whole,
                        "sentence_match", indices));
                }
                else
                {
                    AddClipped(turn, turn.IsOverlap ? "overlap" : "protected_boundary");
                }
                cursor = Math.Max(cursor, turn.EndSample);
            }
            if (end - cursor >= SpeakerTimingAlignment.SHORT_SAMPLES)
            {
                AddGap(cursor, end);
            }
            return;
        }

        var preferred = activity.MaxBy(turn => Length(turn, start, end))!;
        var sameVoice = activity.All(turn => SameVoice(turn.Speaker, preferred.Speaker));
        var strong = activity.Where(turn => Profile(turn.Speaker)?.RoleId is not null).ToArray();
        if (!sameVoice && (speakers is null || strong.Select(turn => Profile(turn.Speaker)!.RoleId).Distinct().Skip(1).Any() ||
            voice?.RoleId is null && HasIndependentVoices(activity, start, end)))
        {
            foreach (var turn in activity)
            {
                AddClipped(turn, "speaker_change");
            }
            return;
        }

        if (strong.Length > 0)
        {
            preferred = strong.MaxBy(turn => Length(turn, start, end))!;
        }
        var expected = Profile(preferred.Speaker)?.RoleId ?? voice?.RoleId;
        var conflicting = expected is { } target && (voice?.RoleId is { } candidate && candidate != target ||
            activity.Any(turn => (turn.SuggestedSpeakerId ?? Profile(turn.Speaker)?.SuggestedSpeakerId) is { } suggested &&
                suggested != target));
        if (conflicting || activity.Any(turn => turn.ReviewReason == "speaker_identity_conflict"))
        {
            output.Add(new(start, end, preferred with { ReviewReason = "speaker_identity_conflict" }, "identity_conflict", indices));
            return;
        }

        var review = activity.Select(turn => turn.ReviewReason)
            .FirstOrDefault(reason => reason is not null and not "speaker_identity_uncertain");
        if (voice?.RoleId is not null && review is null)
        {
            if (strong.Length == 0)
            {
                output.Add(new(start, end, whole, "sentence_match", indices));
                return;
            }
        }
        else if (!sameVoice || activity.Any(turn => turn.ReviewReason is not null) ||
                 speakers is not null && slot.Duration >= SpeakerTimingAlignment.SHORT_SAMPLES &&
                 strong.Sum(turn => Length(turn, start, end)) < SpeakerTimingAlignment.MINIMUM_SAMPLES)
        {
            review ??= "speaker_identity_uncertain";
        }
        if (voice is not null)
        {
            preferred = preferred with { LocalCandidates = voice.Candidates };
        }
        output.Add(new(start, end, preferred with { ReviewReason = review },
            activity.Count > 1 ? "sentence_continuity" : slot.Reason, indices));

        void AddClipped(SpeakerInferenceTurn turn, string reason) =>
            output.Add(new(Math.Max(turn.StartSample, start), Math.Min(turn.EndSample, end), turn, reason, indices));

        void AddGap(long from, long to)
        {
            var pending = whole is null ? null : whole with { ReviewReason = "speaker_identity_uncertain" };
            output.Add(new(from, to, pending, "koumori_only", indices));
        }
    }

    private bool HasIndependentVoices(List<SpeakerInferenceTurn> activity, long start, long end)
    {
        int? first = null;
        foreach (var turn in activity)
        {
            if (Length(turn, start, end) < SpeakerTimingAlignment.SHORT_SAMPLES ||
                Profile(turn.Speaker) is not { IdentityIndex: { } identity, EvidenceCount: >= 2,
                    EvidenceSamples: >= SpeakerRecognitionPolicy.MINIMUM_EVIDENCE })
            {
                continue;
            }

            first ??= identity;
            if (identity != first)
            {
                return true;
            }
        }
        return false;
    }

    private bool IsDuplicateOverlap(List<SpeakerInferenceTurn> activity)
    {
        if (activity.Count < 3 || !activity.Any(turn => !turn.IsOverlap) || !activity.Any(turn => turn.IsOverlap))
        {
            return false;
        }
        var first = activity[0].Speaker;
        return Profile(first)?.RoleId is not null && activity.All(turn => turn.StemFile is null &&
            SameVoice(first, turn.Speaker) && (!turn.IsOverlap ||
                turn.EndSample - turn.StartSample < SpeakerRecognitionPolicy.RELIABLE_OVERLAP));
    }

    private static long Length(SpeakerInferenceTurn turn, long start, long end) =>
        Math.Min(end, turn.EndSample) - Math.Max(start, turn.StartSample);
}
