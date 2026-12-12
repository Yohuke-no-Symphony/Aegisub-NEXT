using System.ComponentModel;
using System.Text.RegularExpressions;
using AegiNext.Mcp.Protocol;
using AegiNext.Media.Processes;

namespace AegiNext.Desktop.Automation;

internal sealed partial class McpWhisperTranscriber(string? cpuExecutable, (string Path, string Backend)? accelerator,
    Func<string, IReadOnlyList<string>, TimeSpan, string, CancellationToken, MediaToolProcessMonitor?, Task<MediaToolProcessOutput>> run)
{
    internal const int MAXIMUM_BATCH_SIZE = 8;
    private const string CPU = "cpu";
    private const string GPU_RUNTIME_UNAVAILABLE = "gpu_runtime_unavailable";
    private const string GPU_UNAVAILABLE = "gpu_unavailable";
    private const string GPU_INITIALIZATION_FAILED = "gpu_initialization_failed";
    private const string GPU_OUT_OF_MEMORY = "gpu_out_of_memory";
    private const string GPU_DEVICE_LOST = "gpu_device_lost";

    internal async Task<McpWhisperExecution> TranscribeAsync(McpSpeechComputeMode mode, IReadOnlyList<string> arguments,
        string directory, string outputBase, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var execution = await TranscribeCoreAsync(mode, arguments, directory, [outputBase], timeout, default, null, false, cancellationToken)
            .ConfigureAwait(false);
        return new(execution.TranscriptPaths[0], execution.ComputeBackend, execution.ComputeFallbackReason);
    }

    internal Task<McpWhisperBatchExecution> TranscribeBatchAsync(McpSpeechComputeMode mode, IReadOnlyList<string> arguments,
        string directory, IReadOnlyList<string> outputBases, TimeSpan timeout, TimeSpan inactivityTimeout,
        Action<double> reportProgress, CancellationToken cancellationToken, bool detailedOutput = false)
    {
        if (outputBases.Count is < 1 or > MAXIMUM_BATCH_SIZE)
        {
            throw new ArgumentOutOfRangeException(nameof(outputBases));
        }

        var published = 0d;
        void Report(double completed)
        {
            if (completed > published)
            {
                published = completed;
                reportProgress(completed);
            }
        }

        return TranscribeCoreAsync(mode, arguments, directory, outputBases, timeout, inactivityTimeout, Report, detailedOutput, cancellationToken);
    }

    private async Task<McpWhisperBatchExecution> TranscribeCoreAsync(McpSpeechComputeMode mode, IReadOnlyList<string> arguments,
        string directory, IReadOnlyList<string> outputBases, TimeSpan timeout, TimeSpan inactivityTimeout, Action<double>? reportProgress,
        bool detailedOutput, CancellationToken cancellationToken)
    {
        string? fallbackReason = null;
        if (mode != McpSpeechComputeMode.CPU)
        {
            fallbackReason = GPU_RUNTIME_UNAVAILABLE;
            if (accelerator is { } gpu)
            {
                var gpuOutputs = outputBases.Select(path => path + "-gpu").ToArray();
                var attempt = await TryRunGpuAsync(gpu.Path, arguments, directory, gpuOutputs, timeout, inactivityTimeout, reportProgress,
                    detailedOutput, cancellationToken).ConfigureAwait(false);
                if (attempt is { } result)
                {
                    fallbackReason = GetGpuFailure(result, gpu.Backend);
                    if (result.ExitCode == 0)
                    {
                        var transcripts = RequireResults(result, gpuOutputs);
                        if (HasGpuEvidence(result.StandardError, gpu.Backend))
                        {
                            return new(transcripts, gpu.Backend);
                        }
                        if (fallbackReason is GPU_UNAVAILABLE or GPU_INITIALIZATION_FAILED)
                        {
                            if (mode == McpSpeechComputeMode.AUTO)
                            {
                                return new(transcripts, CPU, fallbackReason);
                            }
                        }
                        else
                        {
                            throw new McpOperationException("speech_gpu_unverified", "Whisper did not report a verifiable GPU backend.");
                        }
                    }
                    else if (fallbackReason is null)
                    {
                        throw RecognitionFailed(result);
                    }
                }
            }
            if (mode == McpSpeechComputeMode.GPU)
            {
                throw new McpOperationException("speech_gpu_unavailable", $"Whisper GPU compute is unavailable ({fallbackReason}).");
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (cpuExecutable is null || !await VerifyVersionAsync(cpuExecutable, directory, cancellationToken).ConfigureAwait(false))
        {
            throw new McpOperationException("speech_runtime_unavailable", "The AegiNext Whisper CPU executable is unavailable or incompatible.");
        }
        var cpu = await RunTranscriptionAsync(cpuExecutable, arguments, directory, outputBases, useGpu: false, timeout, inactivityTimeout,
            reportProgress, detailedOutput, cancellationToken).ConfigureAwait(false);
        return new(RequireResults(cpu, outputBases), CPU, fallbackReason);
    }

    private async Task<MediaToolProcessOutput?> TryRunGpuAsync(string executable, IReadOnlyList<string> arguments,
        string directory, IReadOnlyList<string> outputBases, TimeSpan timeout, TimeSpan inactivityTimeout, Action<double>? reportProgress,
        bool detailedOutput, CancellationToken cancellationToken)
    {
        try
        {
            return await VerifyVersionAsync(executable, directory, cancellationToken).ConfigureAwait(false)
                ? await RunTranscriptionAsync(executable, arguments, directory, outputBases, useGpu: true, timeout, inactivityTimeout,
                    reportProgress, detailedOutput, cancellationToken).ConfigureAwait(false)
                : null;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    private async Task<bool> VerifyVersionAsync(string executable, string directory, CancellationToken cancellationToken) =>
        McpWhisperRuntime.IsCompatible(await run(executable, ["--version"], TimeSpan.FromSeconds(10), directory, cancellationToken, null)
            .ConfigureAwait(false));

    private Task<MediaToolProcessOutput> RunTranscriptionAsync(string executable, IReadOnlyList<string> arguments,
        string directory, IReadOnlyList<string> outputBases, bool useGpu, TimeSpan timeout, TimeSpan inactivityTimeout,
        Action<double>? reportProgress, bool detailedOutput, CancellationToken cancellationToken)
    {
        var command = new List<string>(arguments);
        if (!useGpu)
        {
            command.AddRange(["--no-gpu", "--no-prints"]);
        }

        var relativeOutputs = outputBases.Select(path => Path.GetRelativePath(directory, path)).ToArray();
        MediaToolProcessMonitor? monitor = null;
        if (reportProgress is not null)
        {
            command.Add("--print-progress");
            var progress = new McpWhisperBatchProgress(relativeOutputs, reportProgress);
            monitor = new(inactivityTimeout, OnStandardErrorLine: progress.Observe);
        }

        command.Add(detailedOutput ? "--output-json-full" : "--output-json");
        foreach (var output in relativeOutputs)
        {
            command.Add("--output-file");
            command.Add(output);
        }

        return run(executable, command, timeout, directory, cancellationToken, monitor);
    }

    private static string[] RequireResults(MediaToolProcessOutput output, IReadOnlyList<string> outputBases)
    {
        var paths = outputBases.Select(path => path + ".json").ToArray();
        if (output.ExitCode != 0 || paths.Any(path => !File.Exists(path)))
        {
            throw RecognitionFailed(output);
        }

        return paths;
    }

    private static McpOperationException RecognitionFailed(MediaToolProcessOutput output) =>
        new("speech_recognition_failed", $"Whisper could not transcribe the clip. {output.StandardError.Trim()}");

    private static bool HasGpuEvidence(string log, string backend)
    {
        var prefix = backend == McpWhisperRuntime.METAL ? "MTL" : "Vulkan";
        var buffers = GpuBuffer().Matches(log).Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        return GpuInitialization().Matches(log).Any(match =>
        {
            var device = match.Groups[1].Value;
            return device.StartsWith(prefix, StringComparison.Ordinal) && buffers.Contains(device) &&
                !log.Contains($"whisper_backend_init_gpu: failed to initialize {device} backend", StringComparison.Ordinal);
        });
    }

    private static string? GetGpuFailure(MediaToolProcessOutput output, string backend)
    {
        var log = output.StandardError;
        if (ContainsAny(log, "invalid model data", "failed to read audio file", "for writing"))
        {
            return null;
        }
        if (backend == McpWhisperRuntime.VULKAN && (unchecked((uint)output.ExitCode) is 0xc06d007e or 0xc06d007f or 0xc0000135 ||
            ContainsAny(log, "Vulkan 1.2 required", "ErrorIncompatibleDriver", "VK_ERROR_INCOMPATIBLE_DRIVER")))
        {
            return GPU_RUNTIME_UNAVAILABLE;
        }
        if (GpuAllocationFailed().IsMatch(log) || ContainsAny(log, "VK_ERROR_OUT_OF_DEVICE_MEMORY", "ErrorOutOfDeviceMemory",
            "MTLCommandBufferErrorOutOfMemory", "Insufficient Memory", "(out of memory)"))
        {
            return GPU_OUT_OF_MEMORY;
        }
        if (ContainsAny(log, "VK_ERROR_DEVICE_LOST", "ErrorDeviceLost", "MTLCommandBufferErrorDeviceRemoved"))
        {
            return GPU_DEVICE_LOST;
        }
        if (ContainsAny(log, "whisper_backend_init_gpu: failed to initialize", "does not support 16-bit storage", "ErrorInitializationFailed",
            "VK_ERROR_INITIALIZATION_FAILED", "failed to initialize Metal"))
        {
            return GPU_INITIALIZATION_FAILED;
        }
        return ContainsAny(log, "ggml_vulkan: No devices found.") ||
            output.ExitCode == 0 && log.Contains("whisper_backend_init_gpu: no GPU found", StringComparison.Ordinal)
            ? GPU_UNAVAILABLE : null;
    }

    private static bool ContainsAny(string log, params string[] markers) =>
        markers.Any(marker => log.Contains(marker, StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"(?m)^whisper_backend_init_gpu: using (MTL[0-9]+|Vulkan[0-9]+) backend\r?$", RegexOptions.CultureInvariant)]
    private static partial Regex GpuInitialization();

    [GeneratedRegex(@"(?m)^whisper_model_load:[ \t]+(MTL[0-9]+|Vulkan[0-9]+)(?:_(?:Private|Mapped))?[ \t]+total size =", RegexOptions.CultureInvariant)]
    private static partial Regex GpuBuffer();

    [GeneratedRegex(@"(?m)^ggml_backend_buft_alloc_buffer_n_default: failed to allocate (?:MTL[0-9]+|Vulkan[0-9]+)(?:_(?:Private|Mapped))? buffer", RegexOptions.CultureInvariant)]
    private static partial Regex GpuAllocationFailed();
}
