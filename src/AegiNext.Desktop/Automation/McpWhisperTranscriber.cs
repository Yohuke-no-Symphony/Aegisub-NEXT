using System.ComponentModel;
using System.Text.RegularExpressions;
using AegiNext.Mcp.Protocol;
using AegiNext.Media.Processes;

namespace AegiNext.Desktop.Automation;

internal sealed partial class McpWhisperTranscriber(string? cpuExecutable, (string Path, string Backend)? accelerator,
    Func<string, IReadOnlyList<string>, TimeSpan, string, CancellationToken, Task<MediaToolProcessOutput>> run)
{
    private const string CPU = "cpu";
    private const string GPU_RUNTIME_UNAVAILABLE = "gpu_runtime_unavailable";
    private const string GPU_UNAVAILABLE = "gpu_unavailable";
    private const string GPU_INITIALIZATION_FAILED = "gpu_initialization_failed";
    private const string GPU_OUT_OF_MEMORY = "gpu_out_of_memory";
    private const string GPU_DEVICE_LOST = "gpu_device_lost";

    internal async Task<McpWhisperExecution> TranscribeAsync(McpSpeechComputeMode mode, IReadOnlyList<string> arguments,
        string directory, string outputBase, TimeSpan timeout, CancellationToken cancellationToken)
    {
        string? fallbackReason = null;
        if (mode != McpSpeechComputeMode.CPU)
        {
            fallbackReason = GPU_RUNTIME_UNAVAILABLE;
            if (accelerator is { } gpu)
            {
                var gpuOutput = outputBase + "-gpu";
                var attempt = await TryRunGpuAsync(gpu.Path, arguments, directory, gpuOutput, timeout, cancellationToken).ConfigureAwait(false);
                if (attempt is { } result)
                {
                    fallbackReason = GetGpuFailure(result, gpu.Backend);
                    if (result.ExitCode == 0)
                    {
                        var transcript = RequireResult(result, gpuOutput);
                        if (HasGpuEvidence(result.StandardError, gpu.Backend))
                        {
                            return new(transcript, gpu.Backend);
                        }
                        if (fallbackReason is GPU_UNAVAILABLE or GPU_INITIALIZATION_FAILED)
                        {
                            if (mode == McpSpeechComputeMode.AUTO)
                            {
                                return new(transcript, CPU, fallbackReason);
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
        var cpu = await RunTranscriptionAsync(cpuExecutable, arguments, directory, outputBase, useGpu: false, timeout, cancellationToken)
            .ConfigureAwait(false);
        return new(RequireResult(cpu, outputBase), CPU, fallbackReason);
    }

    private async Task<MediaToolProcessOutput?> TryRunGpuAsync(string executable, IReadOnlyList<string> arguments,
        string directory, string outputBase, TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            return await VerifyVersionAsync(executable, directory, cancellationToken).ConfigureAwait(false)
                ? await RunTranscriptionAsync(executable, arguments, directory, outputBase, useGpu: true, timeout, cancellationToken).ConfigureAwait(false)
                : null;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    private async Task<bool> VerifyVersionAsync(string executable, string directory, CancellationToken cancellationToken) =>
        McpWhisperRuntime.IsCompatible(await run(executable, ["--version"], TimeSpan.FromSeconds(10), directory, cancellationToken)
            .ConfigureAwait(false));

    private Task<MediaToolProcessOutput> RunTranscriptionAsync(string executable, IReadOnlyList<string> arguments,
        string directory, string outputBase, bool useGpu, TimeSpan timeout, CancellationToken cancellationToken)
    {
        string[] outputArguments = ["--output-json", "--output-file", Path.GetRelativePath(directory, outputBase)];
        string[] command = useGpu ? [.. arguments, .. outputArguments] : [.. arguments, "--no-gpu", "--no-prints", .. outputArguments];
        return run(executable, command, timeout, directory, cancellationToken);
    }

    private static string RequireResult(MediaToolProcessOutput output, string outputBase)
    {
        var path = outputBase + ".json";
        return output.ExitCode == 0 && File.Exists(path) ? path : throw RecognitionFailed(output);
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
