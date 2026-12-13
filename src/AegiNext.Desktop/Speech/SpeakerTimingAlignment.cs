using AegiNext.Core.Timing;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerTimingAlignment
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    internal const int MINIMUM_SAMPLES = 150 * RATE / 1000;
    internal const int SHORT_SAMPLES = RATE / 2;
    private const int SHORT_PAUSE = 300 * RATE / 1000;

    internal static IReadOnlyList<SpeakerAnalysisTurn> Align(IReadOnlyList<SpeakerInferenceTurn> activity,
        IReadOnlyList<KoumoriAnalysisRange>? ranges, long sampleCount, MediaTimeRange range, string directory,
        int? maximumSnapMilliseconds = null, bool targeted = false, CancellationToken token = default,
        IReadOnlyList<AnalyzedSpeaker>? speakers = null, IReadOnlyList<int>? sentenceSpeakers = null)
    {
        token.ThrowIfCancellationRequested();
        var selection = SpeakerTimingRanges.OnProjectGrid(range);
        var limit = Math.Min(sampleCount, selection.EndSample - selection.StartSample);
        var snap = (maximumSnapMilliseconds ?? 250) * (RATE / 1000);
        var resolver = new SpeakerSentenceResolver(speakers, targeted);
        var turns = activity.Where(turn => turn.StartSample < limit && turn.EndSample > 0 && turn.EndSample > turn.StartSample)
            .OrderBy(turn => turn.StartSample).ThenBy(turn => turn.EndSample).ToArray();
        var candidates = Sentences(ranges ?? [], limit, turns, resolver, snap);
        var spans = new List<SpeakerAlignedSpan>();
        var first = 0;
        var active = new List<SpeakerInferenceTurn>();
        foreach (var candidate in candidates)
        {
            token.ThrowIfCancellationRequested();
            while (first < turns.Length && turns[first].EndSample <= candidate.Start)
            {
                first++;
            }
            active.Clear();
            for (var i = first; i < turns.Length && turns[i].StartSample < candidate.End; i++)
            {
                if (turns[i].EndSample > candidate.Start)
                {
                    active.Add(turns[i]);
                }
            }

            var index = candidate.CandidateIndices[0];
            var sentence = sentenceSpeakers is not null && index < sentenceSpeakers.Count ? sentenceSpeakers[index] : -1;
            resolver.Resolve(spans, candidate, sentence, active);
        }

        AddUncovered(spans, turns, candidates, limit, token);
        var ordered = spans.OrderBy(item => item.Start).ThenBy(item => item.End)
            .ThenBy(item => item.Source?.Speaker ?? -1).ToArray();
        var result = new List<SpeakerAnalysisTurn>();
        foreach (var item in Repair(ordered, resolver, targeted))
        {
            token.ThrowIfCancellationRequested();
            var turn = item.Source;
            var reason = turn?.ReviewReason;
            if (turn is null || speakers is not null && resolver.Profile(turn.Speaker)?.RoleId is null)
            {
                reason ??= "speaker_identity_uncertain";
            }
            if (item.Duration < SHORT_SAMPLES || item.Reason == "uncovered_pause")
            {
                reason ??= "speaker_fragment";
            }
            var speakerId = turn is null ? string.Empty : SpeakerInferenceWorker.SpeakerId(turn.Speaker);
            var path = turn?.StemFile is { } stem ? Path.Combine(directory, stem) : null;
            var projectStart = new MediaTime(selection.StartSample + item.Start, RATE);
            var projectEnd = new MediaTime(selection.StartSample + item.End, RATE);
            result.Add(new(result.Count, speakerId, item.Start, item.End,
                projectStart < range.Start ? range.Start : projectStart, projectEnd > range.End ? range.End : projectEnd,
                turn?.IsOverlap == true, reason, path, turn?.StartSample ?? 0)
            {
                SuggestedSpeakerId = turn?.SuggestedSpeakerId,
                LocalCandidates = turn?.LocalCandidates ?? [],
                TimingReason = item.Reason,
                CandidateIndices = item.CandidateIndices
            });
        }
        return result;
    }

    private static List<SpeakerAlignedSpan> Sentences(IReadOnlyList<KoumoriAnalysisRange> ranges, long limit,
        SpeakerInferenceTurn[] turns, SpeakerSentenceResolver resolver, int snap)
    {
        var handoffs = new List<long>();
        for (var i = 1; i < turns.Length; i++)
        {
            var left = turns[i - 1];
            var right = turns[i];
            if (left.EndSample == right.StartSample && !left.IsOverlap && !right.IsOverlap &&
                !resolver.SameVoice(left.Speaker, right.Speaker))
            {
                handoffs.Add(right.StartSample);
            }
        }

        var result = new List<SpeakerAlignedSpan>();
        foreach (var (index, candidate) in ranges.Index().OrderBy(item => Math.Max(0, item.Item.StartSample))
                     .ThenByDescending(item => item.Item.EndSample))
        {
            var start = Math.Max(0, candidate.StartSample);
            var end = Math.Min(limit, candidate.EndSample);
            if (end <= start)
            {
                continue;
            }

            if (result.Count > 0 && result[^1].End >= end)
            {
                var previous = result[^1];
                result[^1] = previous with { CandidateIndices = [.. previous.CandidateIndices, index] };
                continue;
            }

            if (result.Count > 0 && result[^1].End > start)
            {
                start += (result[^1].End - start) / 2;
                result[^1] = result[^1] with { End = start };
            }

            result.Add(new(start, end, null, "koumori", [index]));
        }

        for (var i = 1; i < result.Count; i++)
        {
            var a = result[i - 1];
            var b = result[i];
            if (a.End != b.Start || handoffs.Count == 0)
            {
                continue;
            }
            var at = handoffs.BinarySearch(b.Start);
            if (at >= 0)
            {
                continue;
            }
            at = ~at;
            if (at > 0 && (at == handoffs.Count || b.Start - handoffs[at - 1] < handoffs[at] - b.Start))
            {
                at--;
            }
            var split = handoffs[at];
            if (Math.Abs(split - b.Start) <= snap && split - a.Start >= MINIMUM_SAMPLES && b.End - split >= MINIMUM_SAMPLES)
            {
                result[i - 1] = a with { End = split, Reason = "speaker_change" };
                result[i] = b with { Start = split, Reason = "speaker_change" };
            }
        }

        return result;
    }

    private static void AddUncovered(List<SpeakerAlignedSpan> output, SpeakerInferenceTurn[] turns,
        List<SpeakerAlignedSpan> candidates, long limit, CancellationToken token)
    {
        var first = 0;
        foreach (var turn in turns)
        {
            token.ThrowIfCancellationRequested();
            var start = Math.Max(0, turn.StartSample);
            var end = Math.Min(limit, turn.EndSample);
            var cursor = start;
            while (first < candidates.Count && candidates[first].End <= start)
            {
                first++;
            }
            for (var i = first; i < candidates.Count && candidates[i].Start < end; i++)
            {
                var candidate = candidates[i];
                if (candidate.Start - cursor >= SHORT_SAMPLES)
                {
                    var internalPause = cursor > start && candidate.Start - cursor < RATE && !turn.IsOverlap;
                    output.Add(new(cursor, candidate.Start, turn, internalPause ? "uncovered_pause" : "uncovered_activity", []));
                }
                cursor = Math.Max(cursor, candidate.End);
            }
            if (cursor == start || end - cursor >= SHORT_SAMPLES)
            {
                output.Add(new(cursor, end, turn, candidates.Count == 0 ? "activity_only" : "uncovered_activity", []));
            }
        }
    }

    private static IEnumerable<SpeakerAlignedSpan> Repair(SpeakerAlignedSpan[] spans, SpeakerSentenceResolver resolver,
        bool targeted)
    {
        for (var i = 0; i < spans.Length; i++)
        {
            var current = spans[i];
            while (!targeted && i + 1 < spans.Length && CanJoin(current, spans[i + 1], resolver))
            {
                var next = spans[++i];
                current = new(current.Start, next.End, current.Duration >= next.Duration ? current.Source : next.Source,
                    "fragment_join", [.. current.CandidateIndices, .. next.CandidateIndices]);
            }
            yield return current;
        }
    }

    private static bool CanJoin(SpeakerAlignedSpan left, SpeakerAlignedSpan right, SpeakerSentenceResolver resolver)
    {
        var gap = right.Start - left.End;
        if (gap is < 0 or > SHORT_PAUSE || left.Source is not { IsOverlap: false, StemFile: null } a ||
            right.Source is not { IsOverlap: false, StemFile: null } b || a.ReviewReason != b.ReviewReason ||
            !resolver.SameVoice(a.Speaker, b.Speaker))
        {
            return false;
        }
        if (left.CandidateIndices.Count == 0 && right.CandidateIndices.Count == 0 && gap == 0 && a.Speaker != b.Speaker)
        {
            return true;
        }
        return (left.Duration < SHORT_SAMPLES || right.Duration < SHORT_SAMPLES) &&
            (a.EndSample > right.Start || b.StartSample < left.End || gap == 0 && a.Speaker == b.Speaker);
    }
}
