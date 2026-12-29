using System.Diagnostics;
using System.Text.Json;
using AegiNext.Inference;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerInferenceWorker
{
    internal const string INPUT = SpeakerInferencePipeline.INPUT;
    internal const string OUTPUT = "inference.json";
    internal const int BACKEND_FAILURE = 2;
    internal const string BACKEND_ERROR_PREFIX = "AEGINEXT_SPEAKER_BACKEND_FAILURE ";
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
            request.ValidateStep();
            Directory.SetCurrentDirectory(Path.GetDirectoryName(Path.GetFullPath(requestPath))!);
            var backend = request.Backend ?? throw new InvalidDataException("Missing speaker backend.");
            if (OperatingSystem.IsWindows() && backend != InferenceBackend.Cpu)
            {
                // The parent removes this directory even when cancellation kills the worker during ORT profiling.
                Environment.SetEnvironmentVariable("TMP", Environment.CurrentDirectory);
                Environment.SetEnvironmentVariable("TEMP", Environment.CurrentDirectory);
            }
            SpeakerInferenceOutput output;
            if (request.Nemotron)
            {
                SpeakerNemotron.Analyze(new SpeakerWaveFile(Path.Combine("..", INPUT)), Report);
                output = new([], []) { Executions = [new(SpeakerExecution.SEGMENTATION, InferenceBackend.Cpu,
                    "CPUExecutionProvider", true)] };
            }
            else
            {
                SpeakerNativeRuntime.Initialize(backend);
                var execution = new SpeakerExecution(backend);
                output = Analyze(request, execution, Report);
                output = output with { Executions = execution.CompleteAsync().GetAwaiter().GetResult() };
            }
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
        if (request.Mixtures is { } plan)
        {
            using var encoder = new SpeakerVoiceEncoder(SpeakerRuntimeAdapter.ModelPath(models.EmbeddingPath, "embedding.onnx"), execution);
            var source = new SpeakerWaveFile(Path.Combine("..", INPUT));
            var scores = SpeakerSond.Evaluate(plan, source, encoder, execution,
                (done, total) => report(SpeakerInferenceProgress.REVIEW, done, total));
            return new([], []) { Scores = scores };
        }
        if (request.CamWindows is { } windows)
        {
            var embeddingPath = SpeakerRuntimeAdapter.ModelPath(models.EmbeddingPath, "embedding.onnx");
            using var encoder = new SpeakerVoiceEncoder(embeddingPath, execution);
            var source = new SpeakerWaveFile(Path.Combine("..", INPUT));
            // Each native CPU session owns two threads. Other backends share a single session.
            var workers = execution.Backend == InferenceBackend.Cpu && windows.Count >= 256
                ? Math.Clamp(Environment.ProcessorCount / 4, 1, 3) : 1;
            var extraSessions = new List<SpeakerVoiceEncoder>();
            var encoders = new List<Func<float[], float[]?>> { encoder.Embed };
            try
            {
                for (var i = 1; i < workers; i++)
                {
                    var session = new SpeakerVoiceEncoder(embeddingPath, new(InferenceBackend.Cpu));
                    extraSessions.Add(session);
                    encoders.Add(session.Embed);
                }
                var result = SpeakerInferencePipeline.AnalyzeWindows(request, source, encoder.EmbedReference,
                    encoders, report);
                if (workers > 1 && result.Observations!.Any(item => item.Vector is not null))
                {
                    execution.RecordNative(SpeakerExecution.EMBEDDING);
                }
                return result;
            }
            finally
            {
                foreach (var session in extraSessions)
                {
                    session.Dispose();
                }
            }
        }
        using var runtime = new SpeakerRuntimeAdapter(models, execution,
            models.EmbeddingModelId == SpeakerModelCatalog.CAM_PLUS_ID);
        return SpeakerInferencePipeline.Analyze(request, null, runtime, Environment.CurrentDirectory, report);
    }

    internal static List<SpeakerEnrollment> Enroll(SpeakerInferenceRequest request, Func<float[], float[]?> encode,
        Dictionary<string, float[]> computed, Action<string, long, long> report) =>
        SpeakerInferencePipeline.Enroll(request, encode, computed, report);

    internal static string SpeakerId(int cluster) => SpeakerInferencePipeline.SpeakerId(cluster);
}
