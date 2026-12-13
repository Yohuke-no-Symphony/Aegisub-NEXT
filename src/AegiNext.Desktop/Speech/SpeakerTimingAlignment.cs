using AegiNext.Core.Timing;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerTimingAlignment
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    private const int SPEECH_GAP = RATE / 2;

    internal static IReadOnlyList<SpeakerAnalysisTurn> Align(IReadOnlyList<SpeakerInferenceTurn> activity,
        IReadOnlyList<KoumoriAnalysisRange>? ranges, long sampleCount, MediaTimeRange range, string directory,
        int? maximumSnapMilliseconds = null, bool targeted = false, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var limit = Math.Min(sampleCount, range.Duration.ToTimestamp(new(1, RATE), MediaTimeRounding.TO_EVEN).Value);
        var snap = (maximumSnapMilliseconds ?? 250) * (RATE / 1000);
        var candidates = Sentences(ranges ?? [], limit);
        var turns = activity.Where(turn => turn.StartSample < limit && turn.EndSample > 0 && turn.EndSample > turn.StartSample)
            .OrderBy(turn => turn.StartSample).ThenBy(turn => turn.EndSample).ToArray();
        var result = new List<SpeakerAnalysisTurn>();
        var previousEnd = 0L;
        var firstCandidate = 0;
        for (var index = 0; index < turns.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var turn = turns[index];
            var start = Math.Max(0, turn.StartSample);
            var end = Math.Min(limit, turn.EndSample);
            var next = index + 1 == turns.Length ? limit : turns[index + 1].StartSample;
            var protectStart = turn.IsOverlap || index > 0 && previousEnd >= start;
            var protectEnd = turn.IsOverlap || index + 1 < turns.Length && next <= end;
            var left = index == 0 ? 0 : previousEnd + (start - previousEnd) / 2;
            var right = index + 1 == turns.Length ? limit : end + (next - end) / 2;
            previousEnd = Math.Max(previousEnd, end);
            while (firstCandidate < candidates.Count && candidates[firstCandidate].EndSample <= start)
            {
                firstCandidate++;
            }

            var first = firstCandidate;
            var afterLast = first;
            while (afterLast < candidates.Count && candidates[afterLast].StartSample < end)
            {
                afterLast++;
            }

            if (first < afterLast)
            {
                var leading = candidates[first];
                var trailing = candidates[afterLast - 1];
                if (IsBoundaryFragment(leading.EndSample - start, start - leading.StartSample, snap))
                {
                    first++;
                }
                if (IsBoundaryFragment(end - trailing.StartSample, trailing.EndSample - end, snap))
                {
                    afterLast--;
                }
            }

            var cursor = start;
            for (var i = first; i < afterLast; i++)
            {
                var candidate = candidates[i];
                var from = Math.Max(cursor, candidate.StartSample);
                var to = Math.Min(end, candidate.EndSample);
                if (to <= from)
                {
                    continue;
                }

                if (candidate.StartSample < start && start - candidate.StartSample <= snap && !protectStart && turn.StemFile is null)
                {
                    from = Math.Max(left, candidate.StartSample);
                }
                if (candidate.EndSample > end && candidate.EndSample - end <= snap && !protectEnd && turn.StemFile is null)
                {
                    to = Math.Min(right, candidate.EndSample);
                }

                if (cursor == start && from > start && (protectStart || from - start > snap) && from - start < SPEECH_GAP)
                {
                    from = start;
                }
                else if (from - cursor >= SPEECH_GAP)
                {
                    Add(turn, cursor, from);
                }

                var final = i + 1 == afterLast;
                if (final && to < end && (protectEnd || end - to > snap) && end - to < SPEECH_GAP)
                {
                    to = end;
                }
                Add(turn, from, to);
                cursor = to;
            }

            if (cursor == start || end - cursor >= SPEECH_GAP)
            {
                Add(turn, cursor, end);
            }
        }

        if (!targeted && candidates.Count > 0)
        {
            var covered = result.OrderBy(turn => turn.StartSample).ToArray();
            foreach (var missing in Unassigned(candidates, covered))
            {
                token.ThrowIfCancellationRequested();
                Add(null, missing.StartSample, missing.EndSample);
            }
        }

        return result.OrderBy(turn => turn.StartSample).ThenBy(turn => turn.EndSample)
            .ThenBy(turn => turn.SpeakerId, StringComparer.Ordinal).Select((turn, index) => turn with { Index = index }).ToArray();

        void Add(SpeakerInferenceTurn? turn, long from, long to)
        {
            var speakerId = turn is null ? string.Empty : SpeakerInferenceWorker.SpeakerId(turn.Speaker);
            var reason = turn is null ? "speaker_identity_uncertain" : turn.ReviewReason;
            var path = turn?.StemFile is { } stem ? Path.Combine(directory, stem) : null;
            var projectStart = range.Start + new MediaTime(from, RATE);
            var projectEnd = range.Start + new MediaTime(to, RATE);
            result.Add(new(0, speakerId, from, to, projectStart, projectEnd > range.End ? range.End : projectEnd,
                turn?.IsOverlap == true, reason, path, turn?.StartSample ?? 0)
            {
                SuggestedSpeakerId = turn?.SuggestedSpeakerId,
                LocalCandidates = turn?.LocalCandidates ?? []
            });
        }
    }

    private static bool IsBoundaryFragment(long inside, long outside, int snap) =>
        inside <= snap && inside < SPEECH_GAP && outside > inside;

    private static List<KoumoriAnalysisRange> Sentences(IReadOnlyList<KoumoriAnalysisRange> ranges, long limit)
    {
        var result = new List<KoumoriAnalysisRange>();
        foreach (var candidate in ranges.OrderBy(value => Math.Max(0, value.StartSample)).ThenByDescending(value => value.EndSample))
        {
            var start = Math.Max(0, candidate.StartSample);
            var end = Math.Min(limit, candidate.EndSample);
            if (end <= start || result.Count > 0 && result[^1].EndSample >= end)
            {
                continue;
            }

            if (result.Count > 0 && result[^1].EndSample > start)
            {
                start += (result[^1].EndSample - start) / 2;
                result[^1] = result[^1] with { EndSample = start };
            }
            result.Add(new(start, end));
        }
        return result;
    }

    private static IEnumerable<KoumoriAnalysisRange> Unassigned(IReadOnlyList<KoumoriAnalysisRange> candidates,
        IReadOnlyList<SpeakerAnalysisTurn> activity)
    {
        var index = 0;
        foreach (var candidate in candidates)
        {
            var from = candidate.StartSample;
            while (index < activity.Count && activity[index].EndSample <= from)
            {
                index++;
            }

            for (var i = index; i < activity.Count && activity[i].StartSample < candidate.EndSample; i++)
            {
                var turn = activity[i];
                if (turn.StartSample - from >= SPEECH_GAP)
                {
                    yield return new(from, turn.StartSample);
                }
                from = Math.Max(from, turn.EndSample);
                if (from >= candidate.EndSample)
                {
                    break;
                }
            }

            if (from == candidate.StartSample || candidate.EndSample - from >= SPEECH_GAP)
            {
                yield return new(from, candidate.EndSample);
            }
        }
    }
}
