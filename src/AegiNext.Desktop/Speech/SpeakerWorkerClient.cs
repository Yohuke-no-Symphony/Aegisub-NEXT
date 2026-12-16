using System.Text.Json;
using AegiNext.Application.Tasks;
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
        if (worker.ExitCode != 0)
        {
            throw new InvalidOperationException($"Speaker analysis failed ({worker.ExitCode}). {worker.StandardError.Trim()}");
        }
        var outputPath = Path.Combine(directory, SpeakerInferenceWorker.OUTPUT);
        SpeakerInferenceOutput output;
        await using (var report = File.OpenRead(outputPath))
        {
            output = await JsonSerializer.DeserializeAsync<SpeakerInferenceOutput>(report, cancellationToken: cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("Missing speaker analysis result.");
        }
        File.Delete(input);
        File.Delete(outputPath);
        return output;
    }
}
