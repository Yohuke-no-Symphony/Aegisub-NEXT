using System.Diagnostics;
using System.Text.Json;
using AegiNext.Inference;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerInferenceWorker
{
    internal const string INPUT = "source.wav";
    internal const string OUTPUT = "inference.json";
    internal const int BACKEND_FAILURE = 2;
    internal const string BACKEND_ERROR_PREFIX = "AEGINEXT_SPEAKER_BACKEND_FAILURE ";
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
            var backend = request.Backend ?? throw new InvalidDataException("Missing speaker backend.");
            if (OperatingSystem.IsWindows() && backend != InferenceBackend.Cpu)
            {
                // The parent removes this directory even when cancellation kills the worker during ORT profiling.
                Environment.SetEnvironmentVariable("TMP", Environment.CurrentDirectory);
                Environment.SetEnvironmentVariable("TEMP", Environment.CurrentDirectory);
            }
            SpeakerNativeRuntime.Initialize(backend);
            var execution = new SpeakerExecution(backend);
            var output = Analyze(request, execution, Report);
            output = output with { Executions = execution.CompleteAsync().GetAwaiter().GetResult() };
            using var file = File.Open(OUTPUT, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            JsonSerializer.Serialize(file, output);
            return 0;
        }
        catch (InferenceBackendException error)
        {
            Console.Error.WriteLine(BACKEND_ERROR_PREFIX + error.Message);
            return BACKEND_FAILURE;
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

    private static SpeakerInferenceOutput Analyze(SpeakerInferenceRequest request, SpeakerExecution execution,
        Action<string, long, long> report)
    {
        var models = request.Models;
        var computed = new Dictionary<string, float[]>(StringComparer.Ordinal);
        var embeddingPath = ModelPath(models.EmbeddingPath, "embedding.onnx");
        if (request.Training)
        {
            using var encoder = new SpeakerVoiceEncoder(embeddingPath, execution);
            Enroll(request, encoder.Embed, computed, report);
            return new([], []) { Computed = computed };
        }
        using var diarizer = new SpeakerDiarizer(ModelPath(models.SegmentationPath, "segmentation.onnx"), embeddingPath, execution);
        var wave = new SpeakerWaveFile(Path.Combine("..", INPUT));
        var turns = diarizer.Analyze(wave, (completed, total) => report(SpeakerInferenceProgress.DIARIZE, completed, total))
            .SelectMany(SplitLongTurn).ToList();
        var referenceCount = request.References.Count;
        var library = Enroll(request, diarizer.Embed, computed, report);
        var index = new SpeakerVoiceIndex(library, SpeakerRecognitionPolicy.ForModel(models.EmbeddingModelId), request.Templates);
        library.Clear();
        var targeted = request.TargetRoleIds is { Count: > 0 };
        var extraction = targeted || turns.Any(turn => turn.IsOverlap) || index.Count > 1;
        using var voxLock = extraction && models.VoxLockEnrollPath is not null && models.VoxLockChunkPath is not null
            ? new SpeakerVoxLock(ModelPath(models.VoxLockEnrollPath, "enroll.onnx"), ModelPath(models.VoxLockChunkPath, "chunk.onnx"), execution) : null;
        void ReportExtraction(long completed, long total) => report(SpeakerInferenceProgress.EXTRACT, completed, total);
        if (targeted)
        {
            if (voxLock is null)
            {
                throw new InvalidOperationException("Target speaker analysis requires both VoxLock models.");
            }
            return TargetSpeakerExtraction.Analyze(request.TargetRoleIds!, index, turns, wave, diarizer, voxLock, ReportExtraction)
                with { Computed = computed };
        }

        var sentences = request.Sentences is { Count: > 0 } ranges
            ? diarizer.AnalyzeSentences(wave, ranges, (completed, total) =>
                report(SpeakerInferenceProgress.REFERENCES, referenceCount + completed, referenceCount + total))
            : null;
        var speakers = SpeakerIdentityResolver.Resolve(diarizer.Profiles, turns, index).ToList();
        var extractionPass = new SpeakerMixtureAnalysis(wave, diarizer, index, voxLock);
        extractionPass.Verify(turns, speakers, ReportExtraction);
        return new(speakers, turns, sentences) { Computed = computed };
    }

    internal static List<SpeakerEnrollment> Enroll(SpeakerInferenceRequest request, Func<float[], float[]?> encode,
        Dictionary<string, float[]> computed, Action<string, long, long> report)
    {
        var library = new List<SpeakerEnrollment>();
        var attempted = new HashSet<string>(StringComparer.Ordinal);
        var known = request.Cached ?? new Dictionary<string, float[]>();
        var models = new Dictionary<(Guid, string), float[]>();
        foreach (var model in request.Templates ?? [])
        {
            for (var index = 0; index < model.SampleHashes.Length; index++)
            {
                models.Add((model.RoleId, model.SampleHashes[index]), model.Embeddings[index]);
            }
        }
        var count = request.References.Count;
        for (var i = 0; i < count; i++)
        {
            report(SpeakerInferenceProgress.REFERENCES, i, count);
            var reference = request.References[i];
            var hash = reference.Sha256;
            float[]? audio = null;
            var vector = hash is null ? null : models.GetValueOrDefault((reference.RoleId, hash))
                ?? known.GetValueOrDefault(hash) ?? computed.GetValueOrDefault(hash);
            if (vector is null && (hash is null || attempted.Add(hash)))
            {
                audio = reference.ReadAudio();
                vector = encode(audio);
                if (hash is not null && vector is not null)
                {
                    computed.Add(hash, vector);
                }
            }
            if (!request.Training && vector is not null)
            {
                library.Add(new(reference, vector, hash is null && request.Models.VoxLockEnrollPath is not null ? audio : null));
            }
        }
        if (count > 0)
        {
            report(SpeakerInferenceProgress.REFERENCES, count, count);
        }
        return library;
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
