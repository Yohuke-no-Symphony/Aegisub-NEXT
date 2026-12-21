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
                foreach (var stem in output.Turns.Select(turn => turn.StemFile).OfType<string>().Distinct(StringComparer.Ordinal))
                {
                    if (stem != Path.GetFileName(stem) || !stem.EndsWith(".wav", StringComparison.Ordinal))
                    {
                        throw new InvalidDataException("Invalid speaker stem path.");
                    }
                    File.Move(Path.Combine(attempt.FullName, stem), Path.Combine(directory, stem));
                }
                return output;
            }
            finally
            {
                attempt.Delete(recursive: true);
            }
        }
    }

    internal static async Task<SpeakerInferenceOutput> RunWithFallbackAsync(SpeakerInferenceRequest request,
        IReadOnlyList<BackendCapability> capabilities, Func<SpeakerInferenceRequest, Task<SpeakerInferenceOutput>> run,
        CancellationToken cancellationToken)
    {
        var candidates = capabilities.ToList();
        var failures = new List<string>();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var backend = InferenceBackendSelector.Select(request.Backend, candidates);
            try
            {
                var output = await run(request with { Backend = backend }).ConfigureAwait(false);
                return output with { ComputeFallbackReason = failures.Count == 0 ? null : string.Join(", ", failures) };
            }
            catch (InferenceBackendException error) when (request.Backend is null && backend != InferenceBackend.Cpu)
            {
                failures.Add($"{backend}: {error.Message}");
                candidates.RemoveAll(candidate => candidate.Backend == backend);
            }
        }
    }

    internal static void RequireWorkerSuccess(int exitCode, string standardError)
    {
        if (exitCode == 0)
        {
            return;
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

    internal static void RequireExecution(SpeakerInferenceRequest request, SpeakerInferenceOutput output)
    {
        var backend = request.Backend ?? throw new InvalidDataException("Missing requested speaker backend.");
        if (!request.Training)
        {
            var segmentation = output.Executions.SingleOrDefault(stage => stage.Stage == SpeakerExecution.SEGMENTATION)
                ?? throw new InferenceBackendException("Missing speaker segmentation execution evidence.");
            segmentation.Require(backend == InferenceBackend.CoreML ? backend : InferenceBackend.Cpu);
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

    private static async Task<SpeakerInferenceOutput> RunWorkerAsync(string directory, SpeakerInferenceRequest request,
        Action<AegiTaskProgress> reportProgress, CancellationToken cancellationToken)
    {
        var input = Path.Combine(directory, "request.json");
        await McpSettingsFile.WritePrivateFileAsync(input, JsonSerializer.SerializeToUtf8Bytes(request), cancellationToken)
            .ConfigureAwait(false);
        reportProgress(new(SpeakerInferenceProgress.LOAD_MODELS));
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
            reportProgress(progress.Total > 0 ? new(progress.Stage, progress.Completed, progress.Total) : new(progress.Stage));
            return true;
        }

        var executable = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "aegi-next.exe" : "aegi-next");
        var worker = await MediaToolProcess.RunAsync(executable, ["--speaker-analysis-worker", input], timeout, 65536, 262144,
            cancellationToken, directory, captureStandardOutput: false,
            monitor: new(inactivityTimeout, OnStandardOutputLine: ObserveWorker)).ConfigureAwait(false);
        RequireWorkerSuccess(worker.ExitCode, worker.StandardError);
        var outputPath = Path.Combine(directory, SpeakerInferenceWorker.OUTPUT);
        SpeakerInferenceOutput output;
        await using (var report = File.OpenRead(outputPath))
        {
            output = await JsonSerializer.DeserializeAsync<SpeakerInferenceOutput>(report, cancellationToken: cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("Missing speaker analysis result.");
        }
        return output;
    }
}
