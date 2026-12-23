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
            using var runtime = new SpeakerRuntimeAdapter(request.Models, execution);
            var wave = request.Training ? null : new SpeakerWaveFile(Path.Combine("..", INPUT));
            var output = SpeakerInferencePipeline.Analyze(request, wave, runtime, Environment.CurrentDirectory, Report);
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

    internal static List<SpeakerEnrollment> Enroll(SpeakerInferenceRequest request, Func<float[], float[]?> encode,
        Dictionary<string, float[]> computed, Action<string, long, long> report) =>
        SpeakerInferencePipeline.Enroll(request, encode, computed, report);

    internal static string SpeakerId(int cluster) => SpeakerInferencePipeline.SpeakerId(cluster);
}
