using AegiNext.Application.Tasks;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Automation;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerPrecisionAnalysis(SpeakerWaveFile original, string directory, long origin,
    SpeakerPrecisionTiming timing, int? maximumSnapMilliseconds)
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    private const int MIN_MISSING = 5 * RATE / 2;
    private const int MIN_RETRY = RATE / 4;
    private const int MIN_LANGUAGE_EVIDENCE = 4 * RATE;
    private const int SHORT_LANGUAGE_WINDOW = 2 * RATE;
    private const string TRANSCRIBE = "SpeechAnalysis.ProgressTranscribe";
    private static readonly TimeSpan timeout = TimeSpan.FromHours(24);
    private static readonly TimeSpan inactivity = TimeSpan.FromMinutes(5);
    private readonly SpeakerPrecisionTranscript transcript = new(timing.Ranges, maximumSnapMilliseconds);

    internal async Task<List<SpeakerAnalysisTurn>> AnalyzeAsync(SpeakerInferenceOutput input, SpeakerRecognitionBatch? transcribe,
        bool targeted, Action<AegiTaskProgress> report, CancellationToken token,
        Func<IReadOnlyList<SpeakerRecognitionInput>, CancellationToken, Task>? primeLanguage = null)
    {
        if (transcribe is null)
        {
            return await ReviewActivityAsync(input.Turns, token).ConfigureAwait(false);
        }

        var planned = SpeakerPrecisionWindows.Plan(input.Turns, timing.Ranges, original.SampleCount, targeted);
        var recognizable = planned.Where(window => window.Region.HasAudio).ToArray();
        if (primeLanguage is not null)
        {
            await PrimeLanguageAsync(recognizable, primeLanguage, report, token).ConfigureAwait(false);
        }
        var primary = await RecognizeAsync(recognizable, transcribe, report, token).ConfigureAwait(false);
        var coverage = new Dictionary<SpeakerPrecisionWindow, List<SpeakerPrecisionLine>>();
        var retry = new List<SpeakerPrecisionWindow>();
        var pending = new Dictionary<SpeakerPrecisionWindow, SpeakerPrecisionWindow>();
        var context = new Dictionary<SpeakerPrecisionRegion, List<SpeakerPrecisionLine>>();
        for (var index = 0; index < recognizable.Length; index++)
        {
            var window = recognizable[index];
            if (!context.TryGetValue(window.Region, out var earlier))
            {
                earlier = [];
                context.Add(window.Region, earlier);
            }
            var accepted = new List<SpeakerPrecisionLine>();
            var repeated = new List<KoumoriAnalysisRange>();
            foreach (var line in primary[index].Where(line => !line.Suspect))
            {
                var targets = transcript.RepeatTargets(line, earlier);
                if (targets.Length == 0)
                {
                    earlier.Add(line);
                    accepted.Add(line);
                    continue;
                }

                repeated.Add(new(line.Start, line.End));
                foreach (var target in targets)
                {
                    var start = Math.Max(window.Region.Start, target.StartSample);
                    var end = Math.Min(window.Region.End, target.EndSample);
                    var focused = window with { LimitStart = Math.Max(window.LimitStart, start - MIN_RETRY), LimitEnd = Math.Min(window.LimitEnd, end + MIN_RETRY) };
                    ScheduleRetry(window, focused, start, end);
                }
            }
            coverage.Add(window, accepted);
            if (window.Region.ReviewActivity)
            {
                continue;
            }

            var known = SpeakerPrecisionWindows.Normalize(accepted.Select(line => new KoumoriAnalysisRange(line.Start, line.End)).Concat(repeated), original.SampleCount);
            var missing = SpeakerPrecisionWindows.Uncovered(window.Start, window.End, known)
                .Where(gap => gap.EndSample - gap.StartSample >= (accepted.Count == 0 ? MIN_RETRY : MIN_MISSING));
            foreach (var gap in missing.Where(gap => HasSignal(window.Region, gap)))
            {
                ScheduleRetry(window, window, gap.StartSample, gap.EndSample);
            }
        }

        var recovered = await RecognizeAsync(retry, transcribe, report, token).ConfigureAwait(false);
        for (var index = 0; index < retry.Count; index++)
        {
            coverage[pending[retry[index]]].AddRange(recovered[index].Where(line => !line.Suspect));
        }

        var knownSpeakers = input.Speakers.Where(speaker => speaker.RoleId.HasValue).Select(speaker => speaker.SpeakerId).ToHashSet(StringComparer.Ordinal);
        var results = new List<SpeakerAnalysisTurn>();
        foreach (var group in planned.GroupBy(window => window.Region))
        {
            var region = group.Key;
            var turn = region.Turn;
            var speaker = !region.Unassigned && turn is not null ? SpeakerInferenceWorker.SpeakerId(turn.Speaker) : string.Empty;
            if (!region.HasAudio)
            {
                await AppendAsync(results, turn, speaker, region.Start, region.End, string.Empty, turn?.ReviewReason, token).ConfigureAwait(false);
                continue;
            }

            var lines = group.SelectMany(window => coverage[window]).OrderBy(line => line.Start).ThenBy(line => line.End).ToArray();
            if (lines.Length == 0)
            {
                await AppendAsync(results, turn, knownSpeakers.Contains(speaker) ? speaker : string.Empty, region.Start, region.End,
                    string.Empty, turn?.ReviewReason ?? "transcription_empty", token).ConfigureAwait(false);
                continue;
            }

            SpeakerPrecisionLine? previous = null;
            foreach (var line in lines)
            {
                if (previous is { } last && line.Start - last.End <= RATE / 4 && string.Equals(line.Text, last.Text, StringComparison.Ordinal))
                {
                    continue;
                }
                var start = Math.Max(previous?.End ?? region.Start, line.Start);
                if (line.End > start)
                {
                    var review = region.Unassigned ? "speaker_identity_uncertain" : turn?.ReviewReason;
                    await AppendAsync(results, turn, speaker, start, line.End, line.Text, review, token).ConfigureAwait(false);
                    previous = line;
                }
            }
        }
        return results;

        void ScheduleRetry(SpeakerPrecisionWindow previous, SpeakerPrecisionWindow limits, long start, long end)
        {
            foreach (var window in SpeakerPrecisionWindows.Recover(limits, start, end))
            {
                if (pending.TryAdd(window, previous))
                {
                    retry.Add(window);
                }
            }
        }
    }

    private async Task<List<SpeakerAnalysisTurn>> ReviewActivityAsync(IReadOnlyList<SpeakerInferenceTurn> input, CancellationToken token)
    {
        var results = new List<SpeakerAnalysisTurn>();
        foreach (var turn in input)
        {
            await AppendAsync(results, turn, SpeakerInferenceWorker.SpeakerId(turn.Speaker), turn.StartSample, turn.EndSample, string.Empty,
                turn.ReviewReason ?? "transcription_unavailable", token).ConfigureAwait(false);
        }
        return results;
    }

    private async Task<List<SpeakerPrecisionLine>[]> RecognizeAsync(IReadOnlyList<SpeakerPrecisionWindow> windows,
        SpeakerRecognitionBatch transcribe, Action<AegiTaskProgress> report, CancellationToken token)
    {
        var result = new List<SpeakerPrecisionLine>[windows.Count];
        var completed = 0;
        foreach (var batch in windows.Chunk(McpWhisperTranscriber.MAXIMUM_BATCH_SIZE))
        {
            token.ThrowIfCancellationRequested();
            var prepared = new SpeakerRecognitionInput[batch.Length];
            try
            {
                for (var index = 0; index < batch.Length; index++)
                {
                    prepared[index] = await PrepareAsync(batch[index], $"recognize-{completed + index}.wav", token).ConfigureAwait(false);
                }

                var batchStart = completed;
                report(new(TRANSCRIBE, batchStart, windows.Count));
                var text = await transcribe(prepared, timeout, inactivity,
                    value => report(new(TRANSCRIBE, batchStart + value, windows.Count)), token).ConfigureAwait(false);
                for (var index = 0; index < batch.Length; index++)
                {
                    result[completed++] = transcript.Collect(batch[index], text[index], origin);
                }
                report(new(TRANSCRIBE, completed, windows.Count));
            }
            finally
            {
                foreach (var input in prepared.OfType<SpeakerRecognitionInput>())
                {
                    File.Delete(input.AudioPath);
                }
            }
        }
        return result;
    }

    private async Task PrimeLanguageAsync(IReadOnlyList<SpeakerPrecisionWindow> windows,
        Func<IReadOnlyList<SpeakerRecognitionInput>, CancellationToken, Task> detect, Action<AegiTaskProgress> report, CancellationToken token)
    {
        var clearSpeech = windows.Where(window => !window.Region.Unassigned && window.Region.Turn is { IsOverlap: false } &&
            window.End - window.Start >= MIN_LANGUAGE_EVIDENCE)
            .OrderByDescending(window => window.End - window.Start).Take(9).OrderBy(window => window.Start).ToArray();
        if (clearSpeech.Length == 0)
        {
            return;
        }

        var representatives = new[] { clearSpeech[0], clearSpeech[clearSpeech.Length / 2], clearSpeech[^1] }.Distinct().ToArray();
        var prepared = new List<SpeakerRecognitionInput>();
        try
        {
            report(new(TRANSCRIBE));
            foreach (var window in representatives)
            {
                prepared.Add(await PrepareAsync(window, $"language-{prepared.Count}.wav", token).ConfigureAwait(false));
            }
            await detect(prepared, token).ConfigureAwait(false);
        }
        finally
        {
            foreach (var input in prepared)
            {
                File.Delete(input.AudioPath);
            }
        }
    }

    private async Task<SpeakerRecognitionInput> PrepareAsync(SpeakerPrecisionWindow window, string name, CancellationToken token)
    {
        var (source, offset) = Audio(window.Region.Turn);
        var path = Path.Combine(directory, name);
        await source.CopyRangeAsync(window.ReadStart - offset, window.ReadEnd - offset, path, token).ConfigureAwait(false);
        return new(path, new(new(ProjectTime(window.ReadStart), 1_000_000), new(ProjectTime(window.ReadEnd), 1_000_000)))
        {
            PreferDetectedLanguage = window.End - window.Start < SHORT_LANGUAGE_WINDOW
        };
    }

    private bool HasSignal(SpeakerPrecisionRegion region, KoumoriAnalysisRange gap)
    {
        var (source, offset) = Audio(region.Turn);
        return SpeakerDiarizer.HasSignal(source.Read(gap.StartSample - offset, checked((int)(gap.EndSample - gap.StartSample))));
    }

    private async Task AppendAsync(List<SpeakerAnalysisTurn> results, SpeakerInferenceTurn? turn, string speaker,
        long start, long end, string text, string? reviewReason, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (start >= end)
        {
            return;
        }

        string? isolated = null;
        if (turn is { StemFile: not null })
        {
            var (stem, offset) = Audio(turn);
            isolated = Path.Combine(directory, $"turn-{results.Count}.wav");
            await stem.CopyRangeAsync(start - offset, end - offset, isolated, token).ConfigureAwait(false);
        }
        results.Add(new(0, speaker, ProjectTime(start), ProjectTime(end), text, turn?.IsOverlap == true, reviewReason, isolated));
    }

    private (SpeakerWaveFile Source, long Offset) Audio(SpeakerInferenceTurn? turn) => turn?.StemFile is { } file
        ? (new(Path.Combine(directory, file)), turn.StartSample) : (original, 0);

    private long ProjectTime(long sample) =>
        origin + new MediaTime(sample, RATE).ToTimestamp(new(1, 1_000_000), MediaTimeRounding.TO_EVEN).Value;
}
