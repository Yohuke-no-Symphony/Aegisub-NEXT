using AegiNext.Desktop.Automation;
using AegiNext.Inference;
using AegiNext.Mcp.Protocol;
using AegiNext.Media.Processes;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class McpWhisperTranscriberTests
{
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData("coreml", "coreml")]
    [InlineData("openvino", "npu-openvino")]
    [InlineData("vitisai", "npu-vitisai")]
    public async Task EncoderRunsBeforeGpuAndReportsItsActualExecution(string variant, string backend)
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var engine = Create("vulkan", (executable, arguments) =>
        {
            Assert.Equal("encoder", executable);
            Assert.Contains("--no-gpu", arguments);
            Assert.DoesNotContain("--no-prints", arguments);
            Assert.Equal(variant == "openvino", arguments.Contains("--ov-e-device"));
            Assert.Equal(variant == "openvino", arguments.Contains("NPU"));
            WriteResult(directory, arguments);
            return new(0, string.Empty, $"aeginext-whisper: encoded {variant}\r\n");
        }, Encoder(variant));

        var automatic = await ExecuteAsync(engine, McpSpeechComputeMode.AUTO, directory);
        var forced = await ExecuteAsync(engine, variant == "coreml" ? McpSpeechComputeMode.COREML : McpSpeechComputeMode.NPU, directory);

        Assert.Equal(backend, automatic.ComputeBackend);
        Assert.Equal(backend, forced.ComputeBackend);
        Assert.Equal(new StageExecution("whisper.encoder", variant == "coreml" ? InferenceBackend.CoreML : InferenceBackend.Npu,
            variant, true), forced.EncoderExecution);
        Assert.Equal(forced.EncoderExecution, automatic.EncoderExecution);
        Assert.Null(automatic.ComputeFallbackReason);
    }

    [Theory]
    [InlineData("openvino", "whisper_ctx_init_openvino_encoder: OpenVINO model loaded")]
    [InlineData("coreml", "whisper_init_state: Core ML model loaded")]
    [InlineData("vitisai", "aeginext-whisper: encoded openvino")]
    public async Task LoadingOrRunningAnotherEncoderCannotSatisfyManualSelection(string variant, string log)
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var engine = Create("vulkan", (program, args) =>
        {
            Assert.Equal("encoder", program);
            WriteResult(directory, args);
            return new(0, string.Empty, log);
        }, Encoder(variant));

        var mode = variant == "coreml" ? McpSpeechComputeMode.COREML : McpSpeechComputeMode.NPU;
        var error = await Assert.ThrowsAsync<McpOperationException>(() => ExecuteAsync(engine, mode, directory));

        Assert.Equal("speech_encoder_unverified", error.Code);
    }

    [Fact]
    public async Task AutomaticModeDiscardsUnverifiedOutputBeforeRetryingOnGpu()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var calls = new List<string>();
        var engine = Create("metal", (program, args) =>
        {
            calls.Add(program);
            WriteResult(directory, args);
            return program == "encoder"
                ? new(0, string.Empty, "whisper_init_state: Core ML model loaded")
                : new(0, string.Empty, "whisper_model_load: MTL0 total size = 1 MB\nwhisper_backend_init_gpu: using MTL0 backend\n");
        }, Encoder("coreml"));

        var execution = await ExecuteAsync(engine, McpSpeechComputeMode.AUTO, directory);

        Assert.Equal(["encoder", "gpu"], calls);
        Assert.Equal("metal", execution.ComputeBackend);
        Assert.Equal("speech_encoder_unverified", execution.ComputeFallbackReason);
        Assert.EndsWith("raw-gpu.json", execution.TranscriptPath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvalidAccelerationAssetsAbortBeforeAnyBackendRuns()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var calls = new List<string>();
        var engine = Create(null, (program, args) =>
        {
            calls.Add(program);
            WriteResult(directory, args);
            return new(0, string.Empty, string.Empty);
        }, Encoder("openvino", verified: false));

        await Assert.ThrowsAsync<McpOperationException>(() => ExecuteAsync(engine, McpSpeechComputeMode.NPU, directory));
        await Assert.ThrowsAsync<McpOperationException>(() => ExecuteAsync(engine, McpSpeechComputeMode.COREML, directory));
        var error = await Assert.ThrowsAsync<McpOperationException>(() => ExecuteAsync(engine, McpSpeechComputeMode.AUTO, directory));
        Assert.Equal("speech_encoder_assets_invalid", error.Code);
        Assert.Empty(calls);
    }

    [Fact]
    public async Task BatchRequiresACompletedEncoderPredictionForEveryInput()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var engine = Create(null, (program, _) =>
        {
            Assert.Equal("encoder", program);
            File.WriteAllText(Path.Combine(directory.Path, "first-openvino.json"), "{}");
            File.WriteAllText(Path.Combine(directory.Path, "second-openvino.json"), "{}");
            return new(0, string.Empty, "aeginext-whisper: encoded openvino\n");
        }, Encoder("openvino"));

        var error = await Assert.ThrowsAsync<McpOperationException>(() => engine.TranscribeBatchAsync(McpSpeechComputeMode.NPU,
            ["--file", "first.wav", "--file", "second.wav"], directory.Path,
            [Path.Combine(directory.Path, "first"), Path.Combine(directory.Path, "second")], timeout, timeout,
            _ => { }, CancellationToken.None));

        Assert.Equal("speech_encoder_unverified", error.Code);
    }

    [Theory]
    [InlineData("metal", "MTL0", "MTL0_Mapped")]
    [InlineData("vulkan", "Vulkan0", "Vulkan0")]
    public async Task ReportsGpuOnlyAfterTheMatchingDeviceLoadedModelBuffers(string backend, string device, string buffer)
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var engine = Create(backend, (executable, arguments) =>
        {
            Assert.Equal("gpu", executable);
            Assert.DoesNotContain("--no-gpu", arguments);
            Assert.DoesNotContain("--no-prints", arguments);
            Assert.Contains("--output-json-full", arguments);
            Assert.DoesNotContain("--output-json", arguments);
            WriteResult(temporary, arguments);
            return new(0, string.Empty, $"whisper_model_load: {buffer} total size = 573.40 MB\r\nwhisper_backend_init_gpu: using {device} backend\r\n");
        });

        var result = await ExecuteAsync(engine, McpSpeechComputeMode.GPU, temporary);

        Assert.Equal(backend, result.ComputeBackend);
        Assert.Null(result.ComputeFallbackReason);
        Assert.EndsWith("raw-gpu.json", result.TranscriptPath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BackendAnnouncementAndHostBuffersAloneDoNotEstablishGpuCompute()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var engine = Create("vulkan", (executable, arguments) =>
        {
            Assert.Equal("gpu", executable);
            WriteResult(temporary, arguments);
            return new(0, string.Empty, "whisper_model_load: Vulkan_Host total size = 12.50 MB\nwhisper_backend_init_gpu: using Vulkan0 backend\n");
        });

        var error = await Assert.ThrowsAsync<McpOperationException>(() => ExecuteAsync(engine, McpSpeechComputeMode.GPU, temporary));

        Assert.Equal("speech_gpu_unverified", error.Code);
    }

    [Theory]
    [InlineData(-1, "ggml_backend_buft_alloc_buffer_n_default: failed to allocate Vulkan0 buffer of size 1", "gpu_out_of_memory")]
    [InlineData(unchecked((int)0xc06d007e), "", "gpu_runtime_unavailable")]
    [InlineData(-1, "ErrorDeviceLost", "gpu_device_lost")]
    public async Task AutomaticFallbackReusesAudioAndHasAnIndependentResultFile(int exit, string log, string reason)
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var calls = new List<string>();
        var engine = Create("vulkan", (executable, arguments) =>
        {
            calls.Add(executable);
            Assert.Equal("audio.wav", arguments[1]);
            Assert.Contains("--output-json-full", arguments);
            Assert.DoesNotContain("--output-json", arguments);
            WriteResult(temporary, arguments);
            if (executable == "gpu")
            {
                Assert.Equal("raw-gpu", arguments[^1]);
                return new(exit, string.Empty, log);
            }
            Assert.Equal("raw", arguments[^1]);
            Assert.Contains("--no-gpu", arguments);
            return new(0, string.Empty, string.Empty);
        });

        var result = await ExecuteAsync(engine, McpSpeechComputeMode.AUTO, temporary);

        Assert.Equal(new[] { "gpu", "cpu" }, calls);
        Assert.Equal("cpu", result.ComputeBackend);
        Assert.Equal(reason, result.ComputeFallbackReason);
        Assert.EndsWith("raw.json", result.TranscriptPath, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompleteCpuResultFromGpuProgramIsUsedOnlyInAutomaticMode(bool forceGpu)
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var engine = Create("metal", (executable, arguments) =>
        {
            Assert.Equal("gpu", executable);
            WriteResult(temporary, arguments);
            return new(0, string.Empty, "whisper_backend_init_gpu: no GPU found\n");
        });

        if (forceGpu)
        {
            var error = await Assert.ThrowsAsync<McpOperationException>(() => ExecuteAsync(engine, McpSpeechComputeMode.GPU, temporary));
            Assert.Equal("speech_gpu_unavailable", error.Code);
        }
        else
        {
            var result = await ExecuteAsync(engine, McpSpeechComputeMode.AUTO, temporary);
            Assert.Equal("cpu", result.ComputeBackend);
            Assert.Equal("gpu_unavailable", result.ComputeFallbackReason);
        }
    }

    [Theory]
    [InlineData("invalid model data (bad magic)")]
    [InlineData("failed to read audio file")]
    [InlineData("failed to open file for writing")]
    public async Task AudioModelAndOutputErrorsNeverRetryEvenAfterGpuDeviceMessages(string failure)
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var engine = Create("vulkan", (executable, _) =>
        {
            Assert.Equal("gpu", executable);
            return new(3, string.Empty, "whisper_backend_init_gpu: no GPU found\n" + failure);
        });

        var error = await Assert.ThrowsAsync<McpOperationException>(() => ExecuteAsync(engine, McpSpeechComputeMode.AUTO, temporary));

        Assert.Equal("speech_recognition_failed", error.Code);
        Assert.Contains(failure, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancellationAndTimeoutDoNotStartCpuFallback()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var canceled = Create("metal", (executable, _) =>
        {
            Assert.Equal("gpu", executable);
            throw new OperationCanceledException();
        });
        var timedOut = Create("metal", (executable, _) =>
        {
            Assert.Equal("gpu", executable);
            throw new TimeoutException();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ExecuteAsync(canceled, McpSpeechComputeMode.AUTO, temporary));
        await Assert.ThrowsAsync<TimeoutException>(() => ExecuteAsync(timedOut, McpSpeechComputeMode.AUTO, temporary));
    }

    [Fact]
    public async Task CpuAndLegacyAutomaticModesStartTheCpuProgramWithoutAnAccelerator()
    {
        using var temporary = new TemporaryWorkbenchDirectory();
        var engine = Create(null, (executable, arguments) =>
        {
            Assert.Equal("cpu", executable);
            Assert.Contains("--no-gpu", arguments);
            WriteResult(temporary, arguments);
            return new(0, string.Empty, string.Empty);
        });

        var cpu = await ExecuteAsync(engine, McpSpeechComputeMode.CPU, temporary);
        var auto = await ExecuteAsync(engine, McpSpeechComputeMode.AUTO, temporary);
        var forced = await Assert.ThrowsAsync<McpOperationException>(() => ExecuteAsync(engine, McpSpeechComputeMode.GPU, temporary));

        Assert.Equal("cpu", cpu.ComputeBackend);
        Assert.Null(cpu.ComputeFallbackReason);
        Assert.Equal("gpu_runtime_unavailable", auto.ComputeFallbackReason);
        Assert.Equal("speech_gpu_unavailable", forced.Code);
    }

    [Fact]
    public async Task AWhisperBatchUsesOneProcessAndReportsProgressForEachIndependentOutput()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var progress = new List<double>();
        var starts = 0;
        var engine = new McpWhisperTranscriber("cpu", null, (_, arguments, _, _, _, monitor) =>
        {
            if (arguments.SequenceEqual(["--version"]))
            {
                Assert.Null(monitor);
                return Task.FromResult(new MediaToolProcessOutput(0, "whisper.cpp version: 1.9.6", string.Empty));
            }

            starts++;
            Assert.Equal(["--file", "first.wav", "--file", "second.wav", "--no-gpu", "--no-prints", "--print-progress", "--output-json",
                "--output-file", "first", "--output-file", "second"], arguments);
            var observe = Assert.IsType<MediaToolProcessMonitor>(monitor).OnStandardErrorLine!;
            Assert.True(observe("whisper_print_progress_callback: progress =  46%"));
            Assert.False(observe("whisper_print_progress_callback: progress =  46%"));
            Assert.True(observe("whisper_print_progress_callback: progress = 100%"));
            Assert.False(observe("output_json: saving output to 'second.json'"));
            Assert.True(observe("output_json: saving output to 'first.json'"));
            Assert.True(observe("whisper_print_progress_callback: progress =  12%"));
            Assert.True(observe("output_json: saving output to 'second.json'"));
            File.WriteAllText(Path.Combine(directory.Path, "first.json"), "{}");
            File.WriteAllText(Path.Combine(directory.Path, "second.json"), "{}");
            return Task.FromResult(new MediaToolProcessOutput(0, string.Empty, string.Empty));
        });
        string[] outputs = [Path.Combine(directory.Path, "first"), Path.Combine(directory.Path, "second")];

        var result = await engine.TranscribeBatchAsync(McpSpeechComputeMode.CPU, ["--file", "first.wav", "--file", "second.wav"],
            directory.Path, outputs, timeout, TimeSpan.FromMinutes(5), progress.Add, CancellationToken.None);

        Assert.Equal(1, starts);
        Assert.Equal([0.46, 0.99, 1, 1.12, 2], progress);
        Assert.Equal(outputs.Select(path => path + ".json"), result.TranscriptPaths);
        Assert.Equal("cpu", result.ComputeBackend);
    }

    [Fact]
    public async Task AWhisperBatchRejectsSuccessWhenAnyWindowIsMissingItsResult()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var engine = Create(null, (_, arguments) =>
        {
            WriteResult(directory, arguments);
            return new(0, string.Empty, string.Empty);
        });

        var error = await Assert.ThrowsAsync<McpOperationException>(() => engine.TranscribeBatchAsync(McpSpeechComputeMode.CPU,
            ["--file", "first.wav", "--file", "second.wav"], directory.Path,
            [Path.Combine(directory.Path, "first"), Path.Combine(directory.Path, "second")], timeout, TimeSpan.FromMinutes(5),
            _ => { }, CancellationToken.None));

        Assert.Equal("speech_recognition_failed", error.Code);
    }

    private static McpWhisperEncoder Encoder(string variant, bool verified = true) =>
        new("encoder", variant, new(variant == "coreml" ? InferenceBackend.CoreML : InferenceBackend.Npu, true),
            _ => Task.FromResult(verified));

    private static McpWhisperTranscriber Create(string? backend, Func<string, IReadOnlyList<string>, MediaToolProcessOutput> run,
        McpWhisperEncoder? encoder = null) =>
        new("cpu", backend is null ? null : ("gpu", backend), (program, arguments, _, _, _, _) =>
            Task.FromResult(arguments.SequenceEqual(["--version"]) ? new(0, "whisper.cpp version: 1.9.6", string.Empty) : run(program, arguments)),
            encoder);

    private static Task<McpWhisperExecution> ExecuteAsync(McpWhisperTranscriber engine, McpSpeechComputeMode mode,
        TemporaryWorkbenchDirectory directory) => engine.TranscribeAsync(mode, ["--file", "audio.wav"], directory.Path,
        Path.Combine(directory.Path, "raw"), timeout, CancellationToken.None);

    private static void WriteResult(TemporaryWorkbenchDirectory directory, IReadOnlyList<string> arguments) =>
        File.WriteAllText(Path.Combine(directory.Path, arguments[^1] + ".json"), "{}");
}
