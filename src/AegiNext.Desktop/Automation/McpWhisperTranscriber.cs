using System.ComponentModel;
using System.Text.RegularExpressions;
using AegiNext.Inference;
using AegiNext.Mcp.Protocol;
using AegiNext.Media.Processes;

namespace AegiNext.Desktop.Automation;

internal sealed partial class McpWhisperTranscriber(string? cpuExecutable, (string Path, string Backend)? accelerator,
    Func<string, IReadOnlyList<string>, TimeSpan, string, CancellationToken, MediaToolProcessMonitor?, Task<MediaToolProcessOutput>> run,
    McpWhisperEncoder? encoder = null)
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
        var execution = await TranscribeCoreAsync(mode, arguments, directory, [outputBase], timeout, default, null, true, cancellationToken)
            .ConfigureAwait(false);
        return new(execution.TranscriptPaths[0], execution.ComputeBackend, execution.ComputeFallbackReason, execution.EncoderExecution);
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
        cancellationToken.ThrowIfCancellationRequested();
        string? fallbackReason = null;
        var selected = SelectBackend(mode);
        if (selected is InferenceBackend.CoreML or InferenceBackend.Npu)
        {
            try
            {
                return await RunEncoderAsync(encoder!, arguments, directory, outputBases, timeout, inactivityTimeout,
                    reportProgress, detailedOutput, cancellationToken).ConfigureAwait(false);
            }
            catch (McpOperationException exception) when (mode == McpSpeechComputeMode.AUTO &&
                exception.Code is "speech_encoder_unavailable" or "speech_encoder_unverified")
            {
                fallbackReason = exception.Code;
                selected = accelerator is null ? InferenceBackend.Cpu : InferenceBackend.Gpu;
            }
        }

        if (selected == InferenceBackend.Gpu)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (accelerator is { } gpu)
            {
                var gpuOutputs = outputBases.Select(path => path + "-gpu").ToArray();
                var attempt = await TryRunGpuAsync(gpu.Path, arguments, directory, gpuOutputs, timeout, inactivityTimeout, reportProgress,
                    detailedOutput, cancellationToken).ConfigureAwait(false);
                if (attempt is { } result)
                {
                    var gpuFailure = GetGpuFailure(result, gpu.Backend);
                    if (result.ExitCode == 0)
                    {
                        var transcripts = RequireResults(result, gpuOutputs);
                        if (HasGpuEvidence(result.StandardError, gpu.Backend))
                        {
                            return new(transcripts, gpu.Backend, fallbackReason);
                        }
                        if (gpuFailure is GPU_UNAVAILABLE or GPU_INITIALIZATION_FAILED)
                        {
                            if (mode == McpSpeechComputeMode.AUTO)
                            {
                                return new(transcripts, CPU, fallbackReason ?? gpuFailure);
                            }
                        }
                        else if (mode == McpSpeechComputeMode.GPU)
                        {
                            throw new McpOperationException("speech_gpu_unverified", "Whisper did not report a verifiable GPU backend.");
                        }
                        gpuFailure ??= "gpu_unverified";
                    }
                    else if (gpuFailure is null)
                    {
                        throw RecognitionFailed(result);
                    }
                    fallbackReason ??= gpuFailure;
                }
            }
            fallbackReason ??= GPU_RUNTIME_UNAVAILABLE;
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
        var cpu = await RunTranscriptionAsync(cpuExecutable, arguments, directory, outputBases, cpuOnly: true, timeout, inactivityTimeout,
            reportProgress, detailedOutput, cancellationToken).ConfigureAwait(false);
        return new(RequireResults(cpu, outputBases), CPU, fallbackReason ?? (mode == McpSpeechComputeMode.AUTO ? GPU_RUNTIME_UNAVAILABLE : null));
    }

    private InferenceBackend SelectBackend(McpSpeechComputeMode mode)
    {
        InferenceBackend? requested = mode switch
        {
            McpSpeechComputeMode.AUTO => null,
            McpSpeechComputeMode.CPU => InferenceBackend.Cpu,
            McpSpeechComputeMode.GPU => InferenceBackend.Gpu,
            McpSpeechComputeMode.COREML => InferenceBackend.CoreML,
            McpSpeechComputeMode.NPU => InferenceBackend.Npu,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        var capabilities = new List<BackendCapability>();
        if (encoder is not null)
        {
            capabilities.Add(encoder.Capability);
        }
        capabilities.Add(new(InferenceBackend.Gpu, accelerator is not null));
        capabilities.Add(new(InferenceBackend.Cpu, cpuExecutable is not null));
        try
        {
            return InferenceBackendSelector.Select(requested, capabilities, encoder?.Capability.Backend == InferenceBackend.CoreML);
        }
        catch (InferenceBackendException exception)
        {
            var code = requested switch
            {
                InferenceBackend.CoreML or InferenceBackend.Npu => "speech_encoder_unavailable",
                InferenceBackend.Gpu => "speech_gpu_unavailable",
                _ => "speech_runtime_unavailable"
            };
            throw new McpOperationException(code, exception.Message);
        }
    }

    private async Task<McpWhisperBatchExecution> RunEncoderAsync(McpWhisperEncoder selected, IReadOnlyList<string> arguments,
        string directory, IReadOnlyList<string> outputBases, TimeSpan timeout, TimeSpan inactivityTimeout, Action<double>? reportProgress,
        bool detailedOutput, CancellationToken cancellationToken)
    {
        bool verified;
        try
        {
            verified = await selected.VerifyAssets(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new McpOperationException("speech_encoder_assets_invalid", exception.Message);
        }
        if (!verified)
        {
            throw new McpOperationException("speech_encoder_assets_invalid", "The Whisper acceleration files failed verification.");
        }

        var outputs = outputBases.Select(path => $"{path}-{selected.Variant}").ToArray();
        MediaToolProcessOutput output;
        try
        {
            if (!await VerifyVersionAsync(selected.Executable, directory, cancellationToken).ConfigureAwait(false))
            {
                throw new McpOperationException("speech_encoder_unavailable", "The Whisper encoder runtime is incompatible.");
            }
            var command = new List<string>(arguments) { "--no-gpu" };
            if (selected.Variant == McpWhisperEncoder.OPENVINO)
            {
                command.AddRange(["--ov-e-device", "NPU"]);
            }
            output = await RunTranscriptionAsync(selected.Executable, command, directory, outputs, cpuOnly: false, timeout,
                inactivityTimeout, reportProgress, detailedOutput, cancellationToken).ConfigureAwait(false);
        }
        catch (Win32Exception exception)
        {
            throw new McpOperationException("speech_encoder_unavailable", exception.Message);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (output.ExitCode != 0 && !ContainsAny(output.StandardError, "invalid model data", "failed to read audio file", "for writing"))
        {
            if (ContainsAny(output.StandardError, "aeginext-whisper: encoder unverified"))
            {
                throw new McpOperationException("speech_encoder_unverified", "Whisper could not verify encoder execution.");
            }
            if (ContainsAny(output.StandardError, "failed to load Core ML model", "failed to init OpenVINO encoder",
                    "failed to load Vitis AI model", "aeginext-whisper: encoder failed") ||
                unchecked((uint)output.ExitCode) is 0xc06d007e or 0xc06d007f or 0xc0000135)
            {
                throw new McpOperationException("speech_encoder_unavailable", "The selected Whisper encoder failed.");
            }
        }
        var transcripts = RequireResults(output, outputs);
        if (!selected.HasExecutionEvidence(output.StandardError, outputs.Length))
        {
            throw new McpOperationException("speech_encoder_unverified", "Whisper did not confirm execution of the selected encoder.");
        }
        return new(transcripts, selected.ComputeBackend, EncoderExecution:
            new("whisper.encoder", selected.Capability.Backend, selected.Variant, true));
    }

    private async Task<MediaToolProcessOutput?> TryRunGpuAsync(string executable, IReadOnlyList<string> arguments,
        string directory, IReadOnlyList<string> outputBases, TimeSpan timeout, TimeSpan inactivityTimeout, Action<double>? reportProgress,
        bool detailedOutput, CancellationToken cancellationToken)
    {
        try
        {
            return await VerifyVersionAsync(executable, directory, cancellationToken).ConfigureAwait(false)
                ? await RunTranscriptionAsync(executable, arguments, directory, outputBases, cpuOnly: false, timeout, inactivityTimeout,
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
        string directory, IReadOnlyList<string> outputBases, bool cpuOnly, TimeSpan timeout, TimeSpan inactivityTimeout,
        Action<double>? reportProgress, bool detailedOutput, CancellationToken cancellationToken)
    {
        var command = new List<string>(arguments);
        if (cpuOnly)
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
