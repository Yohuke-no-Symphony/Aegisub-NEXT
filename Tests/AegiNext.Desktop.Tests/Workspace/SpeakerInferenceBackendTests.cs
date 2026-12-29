using System.Text;
using System.Text.Json;
using AegiNext.Desktop.Speech;
using AegiNext.Inference;
using Microsoft.ML.OnnxRuntime;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class SpeakerInferenceBackendTests
{
    [Fact]
    public void WindowsApplicationRuntimeSupportsTheSherpaImportContract()
    {
        if (OperatingSystem.IsWindows() && System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier == "win-x64")
        {
            _ = OrtEnv.Instance().GetAvailableProviders();
            Assert.True(SpeakerNativeRuntime.HasCompatibleWindowsApi());
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnalysisAndTrainingRequestsRetainTheManualBackend(bool training)
    {
        var request = CreateRequest(InferenceBackend.Npu, training);
        var restored = JsonSerializer.Deserialize<SpeakerInferenceRequest>(JsonSerializer.SerializeToUtf8Bytes(request));
        Assert.NotNull(restored);
        Assert.Equal(InferenceBackend.Npu, restored.Backend);
        Assert.Equal(training, restored.Training);
    }

    [Theory]
    [InlineData("native log without a newline ")]
    [InlineData("native log\r\n")]
    public void BackendFailureRemainsRecognizableAfterNativeDiagnostics(string prefix)
    {
        var error = prefix + SpeakerInferenceWorker.BACKEND_ERROR_PREFIX + "incompatible operator\r\n";
        var failure = Assert.Throws<InferenceBackendException>(() =>
            SpeakerWorkerClient.RequireWorkerSuccess(SpeakerInferenceWorker.BACKEND_FAILURE, error));
        Assert.Equal("incompatible operator", failure.Message);
        Assert.Throws<InvalidOperationException>(() => SpeakerWorkerClient.RequireWorkerSuccess(1, error));
        SpeakerWorkerClient.RequireWorkerSuccess(0, prefix);
    }

    [Fact]
    public void OnlyAnAcceleratedCamCrashBeforeReviewSignalsBackendFailure()
    {
        const int violation = unchecked((int)0xC0000005);
        const string run = "at Microsoft.ML.OnnxRuntime.InferenceSession.RunImpl(...)";
        const string stack = run + "\r\nat AegiNext.Desktop.Speech.SpeakerOnnxEncoder.Run(...)";
        Assert.Throws<InferenceBackendException>(() =>
            SpeakerWorkerClient.RequireWorkerSuccess(violation, stack, InferenceBackend.Gpu));
        Assert.Throws<InferenceBackendException>(() =>
            SpeakerWorkerClient.RequireWorkerSuccess(violation, stack, InferenceBackend.Npu));
        Assert.Throws<InvalidOperationException>(() =>
            SpeakerWorkerClient.RequireWorkerSuccess(violation, stack, InferenceBackend.Cpu));
        Assert.Throws<InvalidOperationException>(() =>
            SpeakerWorkerClient.RequireWorkerSuccess(violation, run, InferenceBackend.Gpu));
        Assert.Throws<InvalidOperationException>(() =>
            SpeakerWorkerClient.RequireWorkerSuccess(1, stack, InferenceBackend.Gpu));
    }

    [Fact]
    public void CamReviewNeverChangesPrimaryGpuShapeOrSwitchesBackAfterBatching()
    {
        var layout = new SpeakerGpuReviewLayout();
        const int rate = SpeakerWaveFile.SAMPLE_RATE;
        Assert.True(layout.AcceptsSingle(rate));
        // Sub-frame changes in PCM length do not change the feature tensor.
        Assert.True(layout.AcceptsSingle(rate + 1));
        for (var i = 0; i < 640; i++)
        {
            var frames = 60 + i * 137 % 640;
            Assert.Equal(frames == 100, layout.AcceptsSingle(frames * 160));
        }
        Assert.True(layout.AcceptsSingle(rate));
        Assert.True(layout.AcceptsSingle(3 * rate, enrollment: true));
        Assert.False(layout.AcceptsSingle(rate));
        Assert.False(layout.AcceptsSingle(rate, enrollment: true));
        Assert.True(layout.AcceptsSingle(3 * rate, enrollment: true));
        layout.BeginWindows();
        Assert.False(layout.AcceptsSingle(rate));
        Assert.False(layout.AcceptsSingle(3 * rate, enrollment: true));
        layout.BeginWindows();
        Assert.False(layout.AcceptsSingle(SpeakerTurnWindows.WIDTH));
        Assert.True(new SpeakerGpuReviewLayout().AcceptsSingle(2 * rate));
    }

    [Fact]
    public void SlowGpuProgressCannotExtendTheReviewIndefinitely()
    {
        Assert.Equal(TimeSpan.FromSeconds(45), SpeakerWorkerClient.ReviewBudget(0, TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromSeconds(45), SpeakerWorkerClient.ReviewBudget(1000, TimeSpan.FromSeconds(5)));
        Assert.Equal(TimeSpan.FromSeconds(6), SpeakerWorkerClient.ReviewBudget(20, TimeSpan.FromSeconds(40)));
        Assert.Equal(TimeSpan.Zero, SpeakerWorkerClient.ReviewBudget(100, TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public async Task BusyScratchFileCannotMaskSuccessOrTheOriginalFailure()
    {
        using var root = new TemporaryWorkbenchDirectory();
        var attempt = Directory.CreateDirectory(Path.Combine(root.Path, "worker-test")).FullName;
        using (File.Open(Path.Combine(attempt, "busy"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await ScratchDirectoryCleanup.RemoveAsync(attempt);
            if (OperatingSystem.IsWindows())
            {
                Assert.True(Directory.Exists(attempt));
            }
        }
        await ScratchDirectoryCleanup.RemoveAsync(attempt);
        Assert.False(Directory.Exists(attempt));
        await ScratchDirectoryCleanup.RemoveAsync(attempt);
    }

    [Fact]
    public async Task OnlyAutomaticModeRetriesAnUnverifiedStage()
    {
        var preferred = InferenceHardware.IsAppleSilicon ? InferenceBackend.CoreML : InferenceBackend.Npu;
        BackendCapability[] available = [new(preferred, true), new(InferenceBackend.Cpu, true)];
        var attempts = new List<InferenceBackend?>();
        Task<SpeakerInferenceOutput> Start(SpeakerInferenceRequest request)
        {
            attempts.Add(request.Backend);
            if (request.Backend == preferred)
            {
                throw new InferenceBackendException("no execution evidence");
            }
            return Task.FromResult(new SpeakerInferenceOutput([], []));
        }

        var output = await SpeakerWorkerClient.RunWithFallbackAsync(CreateRequest(null), available, Start, CancellationToken.None);
        Assert.Equal(new InferenceBackend?[] { preferred, InferenceBackend.Cpu }, attempts);
        Assert.Contains("no execution evidence", output.ComputeFallbackReason);
        attempts.Clear();
        await Assert.ThrowsAsync<InferenceBackendException>(() =>
            SpeakerWorkerClient.RunWithFallbackAsync(CreateRequest(preferred), available, Start, CancellationToken.None));
        Assert.Equal(preferred, Assert.Single(attempts));
    }

    [Fact]
    public async Task InvalidInputsAndCancellationNeverStartAnotherWorker()
    {
        BackendCapability[] available = [new(InferenceBackend.Gpu, true), new(InferenceBackend.Cpu, true)];
        var attempts = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            SpeakerWorkerClient.RunWithFallbackAsync(CreateRequest(null), available, _ =>
            {
                attempts++;
                throw new InvalidDataException("model missing");
            }, CancellationToken.None));
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SpeakerWorkerClient.RunWithFallbackAsync(CreateRequest(null), available, _ =>
            {
                attempts++;
                cancellation.Cancel();
                throw new InferenceBackendException("provider failed");
            }, cancellation.Token));
        Assert.Equal(2, attempts);
    }

    [Fact]
    public void WindowsRequiresVerifiedEmbeddingsAndReportsSeparateCpuSegmentation()
    {
        var request = CreateRequest(InferenceBackend.Npu) with { CamWindows = [] };
        var activity = CreateRequest(InferenceBackend.Cpu) with { Nemotron = true };
        var segmentation = new StageExecution(SpeakerExecution.SEGMENTATION, InferenceBackend.Cpu, "CPUExecutionProvider", true);
        var embedding = new StageExecution(SpeakerExecution.EMBEDDING, InferenceBackend.Npu, "OpenVINOExecutionProvider", true);
        var output = new SpeakerInferenceOutput([], []) { Executions = [segmentation, embedding] };
        SpeakerWorkerClient.RequireExecution(request, output);
        Assert.Throws<InferenceBackendException>(() =>
            SpeakerWorkerClient.RequireExecution(request, output with { Executions = [segmentation] }));
        Assert.Throws<InferenceBackendException>(() =>
            SpeakerWorkerClient.RequireExecution(activity, output with { Executions = [embedding] }));
        Assert.Throws<InferenceBackendException>(() =>
            SpeakerWorkerClient.RequireExecution(request, output with { Executions = [segmentation, embedding with { Verified = false }] }));
        Assert.Throws<InferenceBackendException>(() =>
            SpeakerWorkerClient.RequireExecution(request, output with { Executions = [segmentation, embedding with { Backend = InferenceBackend.Cpu }] }));
        SpeakerWorkerClient.RequireExecution(activity, output with { Executions = [segmentation] });
        SpeakerWorkerClient.RequireExecution(request with { CamWindows = null, Training = true }, output with { Executions = [embedding] });
    }

    [Theory]
    [InlineData("CoreMLExecutionProvider", "Conv", "conv_kernel_time", true)]
    [InlineData("CoreMLExecutionProvider", "CoreML_0", "fused_kernel_time", true)]
    [InlineData("CoreMLExecutionProvider", "Shape", "size_kernel_time", false)]
    [InlineData("CPUExecutionProvider", "Conv", "conv_kernel_time", false)]
    [InlineData("CoreMLExecutionProvider", "Conv", "startup", false)]
    public async Task CoreMLRequiresAComputeKernel(string provider, string operation, string name, bool expected)
    {
        var trace = JsonSerializer.SerializeToUtf8Bytes(new[]
        {
            new { cat = "Node", name, args = new { provider, op_name = operation } }
        });
        using var stream = new MemoryStream(trace);
        Assert.Equal(expected, await SpeakerExecution.HasCoreMLExecutionAsync(stream));
    }

    [Fact]
    public async Task MalformedCoreMLProfileFailsClosed()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("[{"));
        await Assert.ThrowsAsync<InferenceBackendException>(() => SpeakerExecution.HasCoreMLExecutionAsync(stream));
    }

    [Fact]
    public void FeatureFramesPreserveTheSpeakerGridAndGlobalMeanNormalization()
    {
        var bank = new SpeakerFeatureBank();
        var audio = Enumerable.Range(0, SpeakerWaveFile.SAMPLE_RATE).Select(i => (float)Math.Sin(i * 0.08)).ToArray();
        var values = bank.Extract(audio, normalizedSamples: true, subtractMean: true);
        Assert.Equal(100 * SpeakerFeatureBank.BANDS, values.Length);
        Assert.All(values, value => Assert.True(float.IsFinite(value)));
        Assert.Contains(values, value => Math.Abs(value) > 0.01);
        for (var band = 0; band < SpeakerFeatureBank.BANDS; band++)
        {
            var average = Enumerable.Range(0, 100).Average(index => values[index * SpeakerFeatureBank.BANDS + band]);
            Assert.InRange(Math.Abs(average), 0, 1e-5f);
        }
    }

    [Fact]
    public void RejectsAcceleratedVoiceEmbeddingsThatDisagreeWithSherpa()
    {
        SpeakerOnnxEncoder.RequireAgreement([1, 0], [1, 0]);
        Assert.Throws<InferenceBackendException>(() => SpeakerOnnxEncoder.RequireAgreement([1, 0], [0, 1]));
        Assert.Throws<InferenceBackendException>(() => SpeakerOnnxEncoder.RequireAgreement([float.NaN, 0], [1, 0]));
        Assert.Throws<InferenceBackendException>(() => SpeakerOnnxEncoder.RequireAgreement([1, 0], null));
    }

    private static SpeakerInferenceRequest CreateRequest(InferenceBackend? backend, bool training = false) =>
        new(new("segmentation", "embedding", null, null), [], Training: training, Backend: backend);
}
