using AegiNext.Desktop.Automation;
using AegiNext.Mcp.Protocol;
using AegiNext.Media.Processes;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class McpWhisperTranscriberTests
{
    private static readonly TimeSpan timeout = TimeSpan.FromSeconds(10);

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

    private static McpWhisperTranscriber Create(string? backend, Func<string, IReadOnlyList<string>, MediaToolProcessOutput> run) =>
        new("cpu", backend is null ? null : ("gpu", backend), (program, arguments, _, _, _) =>
            Task.FromResult(arguments.SequenceEqual(["--version"]) ? new(0, "whisper.cpp version: 1.9.6", string.Empty) : run(program, arguments)));

    private static Task<McpWhisperExecution> ExecuteAsync(McpWhisperTranscriber engine, McpSpeechComputeMode mode,
        TemporaryWorkbenchDirectory directory) => engine.TranscribeAsync(mode, ["--file", "audio.wav"], directory.Path,
        Path.Combine(directory.Path, "raw"), timeout, CancellationToken.None);

    private static void WriteResult(TemporaryWorkbenchDirectory directory, IReadOnlyList<string> arguments) =>
        File.WriteAllText(Path.Combine(directory.Path, arguments[^1] + ".json"), "{}");
}
