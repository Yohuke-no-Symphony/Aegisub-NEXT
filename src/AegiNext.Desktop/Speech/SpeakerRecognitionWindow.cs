using AegiNext.Core.Timing;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerRecognitionWindow
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;

    internal static IEnumerable<List<SpeakerInferenceTurn>> Group(IEnumerable<SpeakerInferenceTurn> ordered)
    {
        var window = new List<SpeakerInferenceTurn>();
        foreach (var turn in ordered)
        {
            if (window.Count > 0 && (turn.StartSample - window[^1].EndSample > RATE * 3 ||
                turn.EndSample - window[0].StartSample > RATE * 60 || turn.RequiresTargetAudio && turn.StemFile is null))
            {
                yield return window;
                window = [];
            }
            window.Add(turn);
            if (turn.RequiresTargetAudio && turn.StemFile is null)
            {
                yield return window;
                window = [];
            }
        }
        if (window.Count > 0)
        {
            yield return window;
        }
    }

    internal static bool HasAudio(SpeakerInferenceTurn first) => !first.RequiresTargetAudio || first.StemFile is not null;

    internal static SpeakerRecognitionInput? Prepare(IReadOnlyList<SpeakerInferenceTurn> window, SpeakerWaveFile original,
        string directory, long originUs, int index, CancellationToken token)
    {
        var first = window[0];
        if (!HasAudio(first))
        {
            return null;
        }

        var last = window[^1].EndSample;
        var pcm = new float[checked((int)(last - first.StartSample))];
        foreach (var part in window)
        {
            token.ThrowIfCancellationRequested();
            var source = part.StemFile is null ? original : new SpeakerWaveFile(Path.Combine(directory, part.StemFile));
            var samples = source.Read(part.StemFile is null ? part.StartSample : 0, checked((int)(part.EndSample - part.StartSample)));
            samples.CopyTo(pcm, (int)(part.StartSample - first.StartSample));
        }
        var windowPath = Path.Combine(directory, $"recognize-{index}.wav");
        SpeakerWaveFile.Write(windowPath, pcm);
        return new(windowPath, new(new(ProjectTime(first.StartSample, originUs), 1_000_000),
            new(ProjectTime(last, originUs), 1_000_000)));
    }

    internal static async Task AppendAsync(List<SpeakerAnalysisTurn> results, IReadOnlyList<SpeakerInferenceTurn> window,
        SpeakerRecognitionInput? input, IReadOnlyList<SpeakerRecognizedSegment>? text, string directory, long originUs,
        KoumoriAnalyzer? koumori, bool timingUnavailable, CancellationToken token, int? maximumSnapMilliseconds = null)
    {
        token.ThrowIfCancellationRequested();
        var first = window[0];
        var speaker = SpeakerInferenceWorker.SpeakerId(first.Speaker);
        if (input is null)
        {
            results.Add(new(0, speaker, ProjectTime(first.StartSample, originUs), ProjectTime(first.EndSample, originUs),
                string.Empty, first.IsOverlap, first.ReviewReason, null));
            return;
        }

        var snapLimit = maximumSnapMilliseconds is { } ms ? Math.Min(RATE / 6, Math.Clamp(ms, 1, 1000) * RATE / 1000) : RATE / 6;
        var last = window[^1].EndSample;
        var file = new SpeakerWaveFile(input.AudioPath);
        KoumoriAnalysisResult? timing = null;
        if (koumori is not null && text is { Count: > 0 })
        {
            try
            {
                timing = await koumori.AnalyzeAsync(file, cancellationToken: token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or Microsoft.ML.OnnxRuntime.OnnxRuntimeException)
            {
                timingUnavailable = true;
            }
        }
        var used = new HashSet<SpeakerInferenceTurn>();
        var previousEnd = first.StartSample;
        foreach (var segment in (text ?? []).OrderBy(value => value.StartTimeUs))
        {
            if (string.IsNullOrWhiteSpace(segment.Text))
            {
                continue;
            }
            var from = Math.Max(first.StartSample, SpeakerAnalysisEngine.ToSample(segment.StartTimeUs - originUs));
            var to = Math.Min(last, SpeakerAnalysisEngine.ToSample(segment.EndTimeUs - originUs));
            var hits = window.Where(part => from < part.EndSample && to > part.StartSample).ToArray();
            if (hits.Length == 0 || to <= from)
            {
                continue;
            }
            var lower = Math.Max(previousEnd, hits[0].StartSample);
            var upper = hits[^1].EndSample;
            if (lower >= Math.Min(to, upper))
            {
                continue;
            }
            var start = Math.Max(lower, Snap(from, first.StartSample, timing, KoumoriBoundaryKind.Start, snapLimit));
            var end = Math.Min(upper, Snap(to, first.StartSample, timing, KoumoriBoundaryKind.End, snapLimit));
            if (start >= end)
            {
                start = Math.Max(from, lower);
                end = Math.Min(to, upper);
            }
            previousEnd = end;
            foreach (var hit in hits)
            {
                used.Add(hit);
            }
            await AppendTurn(start, end, segment.Text.Trim(), hits.Any(part => part.IsOverlap), hits.Any(part => part.StemFile is not null),
                hits.Select(part => part.ReviewReason).FirstOrDefault(value => value is not null) ??
                (timingUnavailable ? "timing_model_unavailable" : null)).ConfigureAwait(false);
        }
        foreach (var missing in window.Where(value => !used.Contains(value)))
        {
            await AppendTurn(missing.StartSample, missing.EndSample, string.Empty, missing.IsOverlap, missing.StemFile is not null,
                missing.ReviewReason ?? (text is null ? "transcription_unavailable" : "transcription_empty")).ConfigureAwait(false);
        }

        async Task AppendTurn(long start, long end, string words, bool overlap, bool hasStem, string? reviewReason)
        {
            string? isolated = null;
            if (hasStem)
            {
                isolated = Path.Combine(directory, $"turn-{results.Count}.wav");
                await file.CopyRangeAsync(start - first.StartSample, end - first.StartSample, isolated, token).ConfigureAwait(false);
            }
            results.Add(new(0, speaker, ProjectTime(start, originUs), ProjectTime(end, originUs), words, overlap, reviewReason, isolated));
        }
    }

    private static long ProjectTime(long sample, long originUs) =>
        originUs + new MediaTime(sample, RATE).ToTimestamp(new(1, 1_000_000), MediaTimeRounding.TO_EVEN).Value;

    private static long Snap(long sample, long origin, KoumoriAnalysisResult? timing, KoumoriBoundaryKind kind, int maximumDistance)
    {
        var nearest = timing?.Boundaries.Where(value => value.Kind == kind && Math.Abs(origin + value.Sample - sample) <= maximumDistance)
            .MinBy(value => Math.Abs(origin + value.Sample - sample));
        return nearest is null ? sample : origin + nearest.Sample;
    }
}
