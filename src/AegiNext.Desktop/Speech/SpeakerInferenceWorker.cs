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

        var index = new SpeakerVoiceIndex(library, SpeakerRecognitionPolicy.ForModel(models.EmbeddingModelId));
        var targeted = request.TargetRoleIds is { Count: > 0 };
        var extraction = targeted || turns.Any(turn => turn.IsOverlap) || index.Count > 1;
        using var voxLock = extraction && models.VoxLockEnrollPath is not null && models.VoxLockChunkPath is not null
            ? new SpeakerVoxLock(ModelPath(models.VoxLockEnrollPath, "enroll.onnx"), ModelPath(models.VoxLockChunkPath, "chunk.onnx")) : null;
        void ReportExtraction(long completed, long total) => report(SpeakerInferenceProgress.EXTRACT, completed, total);
        if (targeted)
        {
            if (voxLock is null)
            {
                throw new InvalidOperationException("Target speaker analysis requires both VoxLock models.");
            }
            return TargetSpeakerExtraction.Analyze(request.TargetRoleIds!, index, turns, wave, diarizer, voxLock, ReportExtraction);
        }

        var sentences = request.Sentences is { Count: > 0 } ranges
            ? diarizer.AnalyzeSentences(wave, ranges, (completed, total) =>
                report(SpeakerInferenceProgress.REFERENCES, referenceCount + completed, referenceCount + total))
            : null;
        var speakers = SpeakerIdentityResolver.Resolve(diarizer.Profiles, turns, index).ToList();
        var extractionPass = new SpeakerMixtureAnalysis(wave, diarizer, index, voxLock);
        extractionPass.Verify(turns, speakers, ReportExtraction);
        return new(speakers, turns, sentences);
    }

    internal static string SpeakerId(int cluster) => $"speaker-{cluster + 1}";

    private static IEnumerable<SpeakerInferenceTurn> SplitLongTurn(SpeakerInferenceTurn turn)
    {
        for (var start = turn.StartSample; start < turn.EndSample; start += 60 * RATE)
        {
            yield return turn with { StartSample = start, EndSample = Math.Min(turn.EndSample, start + 60 * RATE) };
        }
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
