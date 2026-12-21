using System.Text.Json;
using AegiNext.Inference;
using Microsoft.ML.OnnxRuntime;

namespace AegiNext.Koumori.Tests;

/// <summary>Exercises device availability, real session evidence and upgrade compatibility.</summary>
public sealed class KoumoriBackendTests
{
    /// <summary>Windows builds must carry the matching DirectML runtime even on CPU-only build agents.</summary>
    [Fact]
    public void WindowsRuntimeIncludesDirectML()
    {
        if (System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier != "win-x64")
        {
            return;
        }

        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "DirectML.dll")));
        Assert.Contains("DmlExecutionProvider", OrtEnv.Instance().GetAvailableProviders());
    }

    /// <summary>Only the stages actually run for each package version can report execution.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task CpuSelectionTracksExecutedStagesAndNeverLeaksPreviousEvidence(int schema)
    {
        using var fixture = new KoumoriGenerationSnapTestPackage();
        if (schema == 1)
        {
            fixture.UseLegacyGenerationOnly();
        }
        else if (schema == 2)
        {
            fixture.UseGenerationOnly();
        }
        await using var analyzer = await KoumoriAnalyzer.LoadWithBackendAsync(fixture.DirectoryPath, InferenceBackend.Cpu);
        var source = new KoumoriTestAudioSource(new float[20000]);
        var result = await analyzer.AnalyzeAsync(source);
        Assert.Single(result.Segments);
        Assert.Equal(schema, result.Executions.Count);
        Assert.Equal(schema == 1 ? "generation" : "encoder", result.Executions[0].Stage);
        Assert.Equal(schema == 3 ? "snap" : "generation", result.Executions[^1].Stage);
        Assert.All(result.Executions, stage =>
        {
            Assert.Equal(InferenceBackend.Cpu, stage.Backend);
            Assert.Equal("CPUExecutionProvider", stage.Provider);
            Assert.True(stage.Verified);
        });

        var empty = await analyzer.AnalyzeAsync(source, new(1, 1));
        Assert.Empty(empty.Executions);
    }

    /// <summary>Unsupported accelerators must not silently execute a CPU session.</summary>
    [Fact]
    public async Task MissingProviderIsDisabledAndManualSelectionFails()
    {
        using var fixture = new KoumoriGenerationSnapTestPackage();
        var available = KoumoriBackendProbe.GetCapabilities(fixture.DirectoryPath);
        var backend = OperatingSystem.IsMacOS() ? InferenceBackend.Npu : InferenceBackend.CoreML;
        var unsupported = Assert.Single(available, item => item.Backend == backend);
        Assert.False(unsupported.IsAvailable);
        Assert.Equal("hardware_unavailable", unsupported.Reason);
        Assert.True(Assert.Single(available, item => item.Backend == InferenceBackend.Cpu).IsAvailable);
        await Assert.ThrowsAsync<InferenceBackendException>(() =>
            KoumoriAnalyzer.LoadWithBackendAsync(fixture.DirectoryPath, backend));
    }

    /// <summary>Availability checks use manifest metadata without reading model tensors.</summary>
    [Fact]
    public void IncompletePackageDisablesAcceleratorsWithoutLoadingModelFiles()
    {
        using var fixture = new KoumoriGenerationSnapTestPackage();
        File.Delete(Path.Combine(fixture.DirectoryPath, "encoder.onnx"));
        var capabilities = KoumoriBackendProbe.GetCapabilities(fixture.DirectoryPath);
        Assert.All(capabilities.Where(item => item.Backend != InferenceBackend.Cpu), item =>
        {
            Assert.False(item.IsAvailable);
            Assert.Equal(OnnxBackendProbe.HasDevice(item.Backend) ? "model_unavailable" : "hardware_unavailable", item.Reason);
        });
    }

    /// <summary>Reads a real ORT profile from a two-input 2x2 float MatMul graph.</summary>
    [Fact]
    public void RuntimeTraceMatchesComputeKernelContract()
    {
        var model = Convert.FromHexString("08093A5B0A110A01610A016212017922064D61744D756C120770726F66696C655A130A0161120E0A0C080112080A0208020A0208025A130A0162120E0A0C080112080A0208020A02080262130A0179120E0A0C080112080A0208020A0208024202100D");
        var directory = Directory.CreateTempSubdirectory("Koumori-profile-");
        try
        {
            using var options = new SessionOptions
            {
                ProfileOutputPathPrefix = Path.Combine(directory.FullName, "profile"),
                EnableProfiling = true
            };
            using var session = new InferenceSession(model, options);
            using var input = OrtValue.CreateTensorValueFromMemory(new float[] { 1, 0, 0, 1 }, [2, 2]);
            using var run = new RunOptions();
            using var output = session.Run(run, ["a", "b"], [input, input], ["y"]);
            Assert.Equal([1f, 0f, 0f, 1f], output[0].GetTensorDataAsSpan<float>().ToArray());
            var path = session.EndProfiling();
            Assert.Equal(directory.FullName, Path.GetDirectoryName(path));
            using var profile = JsonDocument.Parse(File.ReadAllBytes(path));
            Assert.True(OnnxBackendSession.HasComputeKernel(profile.RootElement, "CPUExecutionProvider"));
            Assert.False(OnnxBackendSession.HasComputeKernel(profile.RootElement, "CoreMLExecutionProvider"));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>Automatic selection falls through unsupported constant graphs and still respects cancellation.</summary>
    [Fact]
    public async Task AutomaticSelectionHandlesAnUnacceleratedFixtureAndCancellation()
    {
        using var fixture = new KoumoriGenerationSnapTestPackage();
        await using var analyzer = await KoumoriAnalyzer.LoadWithBackendAsync(fixture.DirectoryPath, null);
        var source = new KoumoriTestAudioSource(new float[20000]);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            analyzer.AnalyzeAsync(source, cancellationToken: cancellation.Token));
        Assert.Equal(0, source.ReadCount);
        var result = await analyzer.AnalyzeAsync(source);
        Assert.Single(result.Segments);
        Assert.All(result.Executions, stage => Assert.True(stage.Verified));
        Assert.Equal("encoder", result.Executions[0].Stage);
    }

    /// <summary>Provider discovery, memory copies and CPU kernels are not evidence of acceleration.</summary>
    [Theory]
    [InlineData("Session", "CoreMLExecutionProvider", "MatMul", false)]
    [InlineData("Node", "CPUExecutionProvider", "MatMul", false)]
    [InlineData("Node", "CoreMLExecutionProvider", "MemcpyFromHost", false)]
    [InlineData("Node", "CoreMLExecutionProvider", "Reshape", false)]
    [InlineData("Node", "CoreMLExecutionProvider", "CoreML_123_0", true)]
    [InlineData("Node", "CoreMLExecutionProvider", "4487887436290864525_CoreML_4487887436290864525_0", true)]
    [InlineData("Node", "CoreMLExecutionProvider", "123_Reshape", false)]
    [InlineData("Node", "CoreMLExecutionProvider", "MatMul", true)]
    public void ExecutionEvidenceRequiresProviderKernel(string category, string provider, string operation, bool expected)
    {
        using var profile = JsonDocument.Parse(JsonSerializer.Serialize(new[]
        {
            new { cat = category, name = "encoder_kernel_time", args = new { provider, op_name = operation } }
        }));
        Assert.Equal(expected, OnnxBackendSession.HasComputeKernel(profile.RootElement, "CoreMLExecutionProvider"));
    }
}
