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
        var request = CreateRequest(InferenceBackend.Npu);
        var segmentation = new StageExecution(SpeakerExecution.SEGMENTATION, InferenceBackend.Cpu, "CPUExecutionProvider", true);
        var embedding = new StageExecution(SpeakerExecution.EMBEDDING, InferenceBackend.Npu, "OpenVINOExecutionProvider", true);
        var output = new SpeakerInferenceOutput([], []) { Executions = [segmentation, embedding] };
        SpeakerWorkerClient.RequireExecution(request, output);
        Assert.Throws<InferenceBackendException>(() =>
            SpeakerWorkerClient.RequireExecution(request, output with { Executions = [segmentation] }));
        Assert.Throws<InferenceBackendException>(() =>
            SpeakerWorkerClient.RequireExecution(request, output with { Executions = [embedding] }));
        Assert.Throws<InferenceBackendException>(() =>
            SpeakerWorkerClient.RequireExecution(request, output with { Executions = [segmentation, embedding with { Verified = false }] }));
        Assert.Throws<InferenceBackendException>(() =>
            SpeakerWorkerClient.RequireExecution(request, output with { Executions = [segmentation, embedding with { Backend = InferenceBackend.Cpu }] }));
        SpeakerWorkerClient.RequireExecution(request with { Training = true }, output with { Executions = [embedding] });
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
