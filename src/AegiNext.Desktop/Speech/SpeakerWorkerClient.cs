using System.Diagnostics;
using System.Text.Json;
using AegiNext.Application.Tasks;
using AegiNext.Inference;
using AegiNext.Mcp.Protocol;
using AegiNext.Media.Processes;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerWorkerClient
{
    private static readonly TimeSpan timeout = TimeSpan.FromHours(24);
    private static readonly TimeSpan inactivityTimeout = TimeSpan.FromMinutes(5);

    internal static async Task<SpeakerInferenceOutput> RunAsync(string directory, SpeakerInferenceRequest request,
        Action<AegiTaskProgress> reportProgress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await RunWithFallbackAsync(request, SpeakerBackendProbe.GetCapabilities(), RunAttempt, cancellationToken)
            .ConfigureAwait(false);

        async Task<SpeakerInferenceOutput> RunAttempt(SpeakerInferenceRequest selected)
        {
            var attempt = Directory.CreateDirectory(Path.Combine(directory, "worker-" + Guid.NewGuid().ToString("N")));
            try
            {
                var output = await RunWorkerAsync(attempt.FullName, selected, reportProgress, cancellationToken)
                    .ConfigureAwait(false);
                RequireExecution(selected, output);
                cancellationToken.ThrowIfCancellationRequested();
                return output;
            }
            finally
            {
                await ScratchDirectoryCleanup.RemoveAsync(attempt.FullName).ConfigureAwait(false);
            }
        }
    }

    internal static Task<SpeakerInferenceOutput> RunWithFallbackAsync(SpeakerInferenceRequest request,
        IReadOnlyList<BackendCapability> capabilities, Func<SpeakerInferenceRequest, Task<SpeakerInferenceOutput>> run,
        CancellationToken cancellationToken) =>
        SpeakerInferencePipeline.RunWithFallbackAsync(request, capabilities, run, cancellationToken);

    internal static void RequireWorkerSuccess(int exitCode, string standardError, InferenceBackend? backend = null)
    {
        if (exitCode == 0)
        {
            return;
        }
        // An accelerated CAM++ dispatch can crash while encoding the library,
        // before the first review progress event. Recognize only this stack.
        if (exitCode == unchecked((int)0xC0000005) && backend is InferenceBackend.Gpu or InferenceBackend.Npu &&
            standardError.Contains("Microsoft.ML.OnnxRuntime.InferenceSession.RunImpl(", StringComparison.Ordinal) &&
            standardError.Contains("AegiNext.Desktop.Speech.SpeakerOnnxEncoder.Run(", StringComparison.Ordinal))
        {
            throw new InferenceBackendException($"The {backend} speaker encoder exited with a native access violation.");
        }
        if (exitCode == SpeakerInferenceWorker.BACKEND_FAILURE)
        {
            var marker = standardError.LastIndexOf(SpeakerInferenceWorker.BACKEND_ERROR_PREFIX, StringComparison.Ordinal);
            if (marker >= 0)
            {
                var start = marker + SpeakerInferenceWorker.BACKEND_ERROR_PREFIX.Length;
                throw new InferenceBackendException(standardError[start..].Trim());
            }
        }
        throw new InvalidOperationException($"Speaker analysis failed ({exitCode}). {standardError.Trim()}");
    }

    // Limit both a completely stuck GPU dispatch and a series of slow dispatches.
    // Give the driver time to compile its first graph. Progress earns a bounded
    // amount of additional time, never a fresh startup allowance on every event.
    internal static TimeSpan ReviewBudget(long completed, TimeSpan elapsed)
    {
        const int startupMs = 45_000;
        const int perWindowMs = 50;
        var remaining = startupMs + (double)completed * perWindowMs - elapsed.TotalMilliseconds;
        return TimeSpan.FromMilliseconds(Math.Clamp(remaining, 0, startupMs));
    }

    internal static void RequireExecution(SpeakerInferenceRequest request, SpeakerInferenceOutput output)
    {
        var backend = request.Backend ?? throw new InvalidDataException("Missing requested speaker backend.");
        if (request.Mixtures is not null)
        {
            var sond = output.Executions.SingleOrDefault(stage => stage.Stage == SpeakerExecution.SOND)
                ?? throw new InferenceBackendException("Missing SOND execution evidence.");
            sond.Require(InferenceBackend.Cpu);
        }
        else if (request.Nemotron)
        {
            var segmentation = output.Executions.SingleOrDefault(stage => stage.Stage == SpeakerExecution.SEGMENTATION)
                ?? throw new InferenceBackendException("Missing speaker segmentation execution evidence.");
            segmentation.Require(InferenceBackend.Cpu);
        }

        var embedding = output.Executions.SingleOrDefault(stage => stage.Stage == SpeakerExecution.EMBEDDING);
        if (embedding is not null)
        {
            embedding.Require(backend);
        }
        else if (backend is InferenceBackend.Npu or InferenceBackend.Gpu ||
            output.Computed is { Count: > 0 } || request.Training && backend != InferenceBackend.Cpu)
        {
            throw new InferenceBackendException("Missing speaker embedding execution evidence.");
        }
    }

    internal static async Task<SpeakerInferenceOutput> RunWorkerAsync(string directory, SpeakerInferenceRequest request,
        Action<AegiTaskProgress> reportProgress, CancellationToken cancellationToken)
    {
        var input = Path.Combine(directory, "request.json");
        await McpSettingsFile.WritePrivateFileAsync(input, JsonSerializer.SerializeToUtf8Bytes(request), cancellationToken)
            .ConfigureAwait(false);
        reportProgress(new(SpeakerInferenceProgress.LOAD_MODELS));
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var reviewStart = 0L;
        SpeakerInferenceProgress? lastProgress = null;
        bool ObserveWorker(string line)
        {
            if (!SpeakerInferenceProgress.TryParse(line, out var progress) ||
                (lastProgress is { } previous && previous.Stage == progress.Stage && previous.Total == progress.Total &&
                 previous.Completed >= progress.Completed))
            {
                return false;
            }

            lastProgress = progress;
            if (request.Backend == InferenceBackend.Gpu && progress.Stage == SpeakerInferenceProgress.REVIEW)
            {
                if (reviewStart == 0)
                {
                    reviewStart = Stopwatch.GetTimestamp();
                }
                lifetime.CancelAfter(ReviewBudget(progress.Completed, Stopwatch.GetElapsedTime(reviewStart)));
            }
            reportProgress(progress.Total > 0 ? new(progress.Stage, progress.Completed, progress.Total) : new(progress.Stage));
            return true;
        }

        var executable = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "aegi-next.exe" : "aegi-next");
        MediaToolProcessOutput worker;
        try
        {
            worker = await MediaToolProcess.RunAsync(executable, ["--speaker-analysis-worker", input], timeout, 65536, 262144,
                lifetime.Token, directory, captureStandardOutput: false,
                monitor: new(inactivityTimeout, OnStandardOutputLine: ObserveWorker)).ConfigureAwait(false);
        }
        catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested && lifetime.IsCancellationRequested)
        {
            throw new InferenceBackendException("GPU speaker review exceeded its progress budget.", error);
        }
        if (reviewStart != 0 && worker.ExitCode == unchecked((int)0xC0000005))
        {
            throw new InferenceBackendException("The GPU speaker review worker exited with a native access violation.");
        }
        RequireWorkerSuccess(worker.ExitCode, worker.StandardError, request.Backend);
        var outputPath = Path.Combine(directory, SpeakerInferenceWorker.OUTPUT);
        SpeakerInferenceOutput output;
        await using (var report = File.OpenRead(outputPath))
        {
            output = await JsonSerializer.DeserializeAsync<SpeakerInferenceOutput>(report, cancellationToken: cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("Missing speaker analysis result.");
        }
        if (request.Nemotron)
        {
            // Consume the binary output before the attempt directory is reclaimed.
            var source = new SpeakerWaveFile(Path.Combine(directory, "..", SpeakerInferenceWorker.INPUT));
            var expected = source.SampleCount / SpeakerNemotron.HOP * SpeakerNemotron.TRACKS;
            var binary = Path.Combine(directory, SpeakerNemotron.OUTPUT);
            if (new FileInfo(binary).Length != expected * sizeof(float))
            {
                throw new InvalidDataException("Truncated Nemotron timeline.");
            }
            var bytes = await File.ReadAllBytesAsync(binary, cancellationToken).ConfigureAwait(false);
            output = output with { ActivityLogits = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(bytes).ToArray() };
        }
        return output;
    }
}
