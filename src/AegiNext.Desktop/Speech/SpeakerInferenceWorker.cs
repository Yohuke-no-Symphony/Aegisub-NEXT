using System.Text.Json;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerInferenceWorker
{
    internal const string INPUT = "source.wav";
    internal const string OUTPUT = "inference.json";
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;

    internal static int Run(string requestPath)
    {
        try
        {
            var request = JsonSerializer.Deserialize<SpeakerInferenceRequest>(File.ReadAllBytes(requestPath))
                ?? throw new InvalidDataException("Missing speaker inference request.");
            Directory.SetCurrentDirectory(Path.GetDirectoryName(Path.GetFullPath(requestPath))!);
            SpeakerNativeRuntime.Initialize();
            var output = Analyze(request);
            using var file = File.Open(OUTPUT, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            JsonSerializer.Serialize(file, output);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static SpeakerInferenceOutput Analyze(SpeakerInferenceRequest request)
    {
        var models = request.Models;
        using var diarizer = new SpeakerDiarizer(ModelPath(models.SegmentationPath, "segmentation.onnx"),
            ModelPath(models.EmbeddingPath, "embedding.onnx"));
        var wave = new SpeakerWaveFile(INPUT);
        var turns = diarizer.Analyze(wave).SelectMany(SplitLongTurn).ToList();
        var library = new List<SpeakerEnrollment>();
        foreach (var reference in request.References)
        {
            var sample = new SpeakerWaveFile(reference.AudioPath);
            if (sample.SampleCount < 3 * RATE)
            {
                continue;
            }
            var pcm = sample.Read(0, (int)Math.Min(30 * RATE, sample.SampleCount));
            if (diarizer.Embed(pcm) is { } embedding)
            {
                library.Add(new(reference, embedding, pcm));
            }
        }
        var targeted = request.TargetRoleIds is { Count: > 0 };
        using var voxLock = (targeted || turns.Any(turn => turn.IsOverlap)) && models.VoxLockEnrollPath is not null && models.VoxLockChunkPath is not null
            ? new SpeakerVoxLock(ModelPath(models.VoxLockEnrollPath, "enroll.onnx"), ModelPath(models.VoxLockChunkPath, "chunk.onnx")) : null;
        if (targeted)
        {
            if (voxLock is null)
            {
                throw new InvalidOperationException("Target speaker analysis requires both VoxLock models.");
            }
            return TargetSpeakerExtraction.Analyze(request.TargetRoleIds!, library, turns, wave, diarizer, voxLock);
        }
        var speakers = new List<AnalyzedSpeaker>();
        var matches = diarizer.Profiles.ToDictionary(profile => profile.Index, profile => Match(library, profile));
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
            var reference = match.Enrollment?.Samples ?? profile.CleanReference;
            var enrolled = reference is not null && voxLock is not null && voxLock.Enroll(reference);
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
