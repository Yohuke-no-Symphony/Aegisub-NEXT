using System.Diagnostics;
using System.Text.Json;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerInferenceWorker
{
    internal const string INPUT = "source.wav";
    internal const string OUTPUT = "inference.json";
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    private static readonly TimeSpan progressInterval = TimeSpan.FromMilliseconds(150);

    internal static int Run(string requestPath)
    {
        SpeakerInferenceProgress? lastProgress = null;
        var lastReport = 0L;
        try
        {
            Report(SpeakerInferenceProgress.LOAD_MODELS, 0, 0);
            var request = JsonSerializer.Deserialize<SpeakerInferenceRequest>(File.ReadAllBytes(requestPath))
                ?? throw new InvalidDataException("Missing speaker inference request.");
            Directory.SetCurrentDirectory(Path.GetDirectoryName(Path.GetFullPath(requestPath))!);
            SpeakerNativeRuntime.Initialize();
            var output = Analyze(request, Report);
            using var file = File.Open(OUTPUT, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            JsonSerializer.Serialize(file, output);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }

        void Report(string stage, long completed, long total)
        {
            if (lastProgress is { } previous && previous.Stage == stage && previous.Total == total &&
                (completed <= previous.Completed || completed < total && Stopwatch.GetElapsedTime(lastReport) < progressInterval))
            {
                return;
            }

            lastProgress = new(stage, completed, total);
            lastReport = Stopwatch.GetTimestamp();
            Console.WriteLine(lastProgress.ToProtocolLine());
        }
    }

    private static SpeakerInferenceOutput Analyze(SpeakerInferenceRequest request, Action<string, long, long> report)
    {
        var models = request.Models;
        using var diarizer = new SpeakerDiarizer(ModelPath(models.SegmentationPath, "segmentation.onnx"),
            ModelPath(models.EmbeddingPath, "embedding.onnx"));
        var wave = new SpeakerWaveFile(INPUT);
        var turns = diarizer.Analyze(wave, (completed, total) => report(SpeakerInferenceProgress.DIARIZE, completed, total))
            .SelectMany(SplitLongTurn).ToList();
        var library = new List<SpeakerEnrollment>();
        var referenceCount = request.References.Count;
        for (var i = 0; i < referenceCount; i++)
        {
            report(SpeakerInferenceProgress.REFERENCES, i, referenceCount);
            var reference = request.References[i];
            var sample = new SpeakerWaveFile(reference.AudioPath);
            var pcm = sample.Read(0, (int)Math.Min(30 * RATE, sample.SampleCount));
            if (diarizer.Embed(pcm) is { } embedding)
            {
                library.Add(new(reference, embedding, pcm));
            }
        }
        if (referenceCount > 0)
        {
            report(SpeakerInferenceProgress.REFERENCES, referenceCount, referenceCount);
        }

        var targeted = request.TargetRoleIds is { Count: > 0 };
        var overlapCount = turns.Count(turn => turn.IsOverlap);
        if (targeted || overlapCount > 0)
        {
            report(SpeakerInferenceProgress.EXTRACT, 0, targeted ? 0 : overlapCount);
        }
        using var voxLock = (targeted || overlapCount > 0) && models.VoxLockEnrollPath is not null && models.VoxLockChunkPath is not null
            ? new SpeakerVoxLock(ModelPath(models.VoxLockEnrollPath, "enroll.onnx"), ModelPath(models.VoxLockChunkPath, "chunk.onnx")) : null;
        if (targeted)
        {
            if (voxLock is null)
            {
                throw new InvalidOperationException("Target speaker analysis requires both VoxLock models.");
            }
            return TargetSpeakerExtraction.Analyze(request.TargetRoleIds!, library, turns, wave, diarizer, voxLock,
                (completed, total) => report(SpeakerInferenceProgress.EXTRACT, completed, total));
        }
        var speakers = new List<AnalyzedSpeaker>();
        var matches = diarizer.Profiles.ToDictionary(profile => profile.Index, profile => Match(library, profile));
        var processedOverlaps = 0L;
        foreach (var profile in diarizer.Profiles)
        {
            var match = matches[profile.Index];
            if (match.Enrollment is { } enrollment && matches.Any(other => other.Key != profile.Index &&
                other.Value.Enrollment?.Reference.RoleId == enrollment.Reference.RoleId &&
                other.Value.Score > match.Score - 0.08))
            {
                match = (null, match.Score);
            }
            var display = match.Enrollment?.Reference.Name ?? $"S{profile.Index + 1}";
            speakers.Add(new(SpeakerId(profile.Index), match.Enrollment?.Reference.RoleId, display, match.Score));
            var reference = match.Enrollment;
            if (voxLock is not null && reference is { CanUseVoxLock: false } shortReference)
            {
                reference = library.Where(candidate => candidate.CanUseVoxLock && candidate.Reference.RoleId == shortReference.Reference.RoleId)
                    .MaxBy(candidate => SpeakerAcousticProfile.Similarity(candidate.Embedding, profile.Embedding));
            }
            var samples = reference?.Samples ?? profile.CleanReference;
            var enrolled = samples is not null && voxLock is not null && voxLock.Enroll(samples);
            for (var i = 0; i < turns.Count; i++)
            {
                var turn = turns[i];
                if (turn.Speaker != profile.Index)
                {
                    continue;
                }
                if (!turn.IsOverlap)
                {
                    if (match.Enrollment is null && match.Score.HasValue)
                    {
                        turns[i] = turn with { ReviewReason = "speaker_identity_uncertain" };
                    }
                    continue;
                }
                report(SpeakerInferenceProgress.EXTRACT, processedOverlaps++, overlapCount);
                if (!enrolled || voxLock is null)
                {
                    turns[i] = turn with { ReviewReason = voxLock is null ? "extraction_model_unavailable" : "speaker_reference_unavailable" };
                    continue;
                }
                var start = Math.Max(0, turn.StartSample - RATE / 4);
                var end = Math.Min(wave.SampleCount, turn.EndSample + RATE / 4);
                var mixture = wave.Read(start, checked((int)(end - start)));
                var isolated = voxLock.Isolate(mixture);
                var stem = isolated[(int)(turn.StartSample - start)..(int)(turn.EndSample - start)];
                var verification = diarizer.Embed(stem);
                if (!SpeakerDiarizer.HasSignal(stem) || (verification is not null &&
                    SpeakerAcousticProfile.Similarity(verification, match.Enrollment?.Embedding ?? profile.Embedding) < 0.35))
                {
                    turns[i] = turn with { ReviewReason = "target_voice_unverified" };
                    continue;
                }
                var filename = $"isolated-{i}.wav";
                SpeakerWaveFile.Write(filename, stem);
                turns[i] = turn with { StemFile = filename, ReviewReason = "overlap_review" };
            }
        }
        if (overlapCount > 0)
        {
            report(SpeakerInferenceProgress.EXTRACT, overlapCount, overlapCount);
        }

        return new(speakers, turns);
    }

    internal static string SpeakerId(int cluster) => $"speaker-{cluster + 1}";

    private static IEnumerable<SpeakerInferenceTurn> SplitLongTurn(SpeakerInferenceTurn turn)
    {
        for (var start = turn.StartSample; start < turn.EndSample; start += 60 * RATE)
        {
            yield return turn with { StartSample = start, EndSample = Math.Min(turn.EndSample, start + 60 * RATE) };
        }
    }

    private static (SpeakerEnrollment? Enrollment, double? Score) Match(List<SpeakerEnrollment> library, SpeakerAcousticProfile profile)
    {
        var ranked = library.Select(value => (Enrollment: value, Score: SpeakerAcousticProfile.Similarity(value.Embedding, profile.Embedding)))
            .GroupBy(value => value.Enrollment.Reference.RoleId)
            .Select(group => group.MaxBy(value => value.Score)).OrderByDescending(value => value.Score).Take(2).ToArray();
        return ranked.Length > 0 && ranked[0].Score >= 0.65 && (ranked.Length == 1 || ranked[0].Score - ranked[1].Score >= 0.10)
            ? ranked[0] : (null, ranked.Length > 0 && ranked[0].Score >= 0.5 ? ranked[0].Score : null);
    }

    private static string ModelPath(string path, string alias)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("A speaker model file is missing.", path);
        }
        if (!OperatingSystem.IsWindows() || path.All(char.IsAscii))
        {
            return path;
        }
        File.Copy(path, alias);
        return alias;
    }
}
