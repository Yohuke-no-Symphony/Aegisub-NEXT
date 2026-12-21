using System.Diagnostics;
using System.Text.Json;
using AegiNext.Inference;
using Microsoft.ML.OnnxRuntime;

namespace AegiNext.Koumori;

/// <summary>Runs one ONNX network on an explicit backend, checking the provider used by the compiled graph.</summary>
public sealed class OnnxBackendSession : IDisposable
{
    private readonly Lock gate = new();
    private readonly string provider;
    private readonly string stage;
    private DirectoryInfo? profileDirectory;
    private bool verifiedGraph;

    /// <summary>Applies the backend to fresh session options. The caller retains ownership of the options.</summary>
    public OnnxBackendSession(byte[] model, SessionOptions options, InferenceBackend backend, string stage, string? coreMLCache = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(stage);
        Backend = backend;
        this.stage = stage;
        try
        {
            provider = OnnxBackendProbe.Configure(backend, options, coreMLCache);
            if (backend != InferenceBackend.Cpu)
            {
                profileDirectory = Directory.CreateTempSubdirectory("AegiNext-ort-");
                options.ProfileOutputPathPrefix = Path.Combine(profileDirectory.FullName, "execution");
                options.EnableProfiling = true;
            }
            Session = new(model, options);
        }
        catch (Exception error)
        {
            DeleteProfile();
            if (backend != InferenceBackend.Cpu && OnnxBackendProbe.IsProviderError(error))
            {
                throw new InferenceBackendException($"Cannot create {backend} session for {stage}.", error);
            }
            throw;
        }
    }

    public InferenceBackend Backend { get; }

    public InferenceSession Session { get; }

    public StageExecution? Execution { get; private set; }

    /// <summary>Checks the first successful kernel trace per session and NPU activity on every NPU run.</summary>
    public IDisposableReadOnlyCollection<OrtValue> Run(RunOptions run, IReadOnlyCollection<string> inputs,
        IReadOnlyCollection<OrtValue> values, IReadOnlyCollection<string> outputs, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            Execution = null;
            cancellationToken.ThrowIfCancellationRequested();
            IDisposableReadOnlyCollection<OrtValue>? result = null;
            try
            {
                using var probe = Backend == InferenceBackend.Npu ? NpuExecutionProbe.Start() : null;
                result = Session.Run(run, inputs, values, outputs);
                var active = probe?.Verified ?? true;
                cancellationToken.ThrowIfCancellationRequested();
                if (!verifiedGraph)
                {
                    verifiedGraph = Backend == InferenceBackend.Cpu || VerifyProfile();
                }
                var execution = new StageExecution(stage, Backend, provider, verifiedGraph && active);
                execution.Require(Backend);
                Execution = execution;
                return result;
            }
            catch (Exception error)
            {
                result?.Dispose();
                cancellationToken.ThrowIfCancellationRequested();
                if (Backend != InferenceBackend.Cpu && (OnnxBackendProbe.IsProviderError(error) || error is JsonException))
                {
                    throw new InferenceBackendException($"Failed to run {stage} on {Backend}.", error);
                }
                throw;
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (gate)
        {
            try
            {
                Session.Dispose();
            }
            finally
            {
                DeleteProfile();
            }
        }
    }

    internal static bool HasComputeKernel(JsonElement trace, string provider)
    {
        return trace.ValueKind == JsonValueKind.Array && trace.EnumerateArray().Any(item => IsComputeKernel(item, provider));
    }

    /// <summary>Identifies a computed neural operation in the ORT trace, excluding transfers and session setup.</summary>
    public static bool IsComputeKernel(JsonElement item, string provider)
    {
        return item.ValueKind == JsonValueKind.Object && item.TryGetProperty("cat", out var category)
            && category.ValueKind == JsonValueKind.String && category.ValueEquals("Node")
            && item.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
            && name.GetString()!.EndsWith("_kernel_time", StringComparison.Ordinal)
            && item.TryGetProperty("args", out var args) && args.ValueKind == JsonValueKind.Object
            && args.TryGetProperty("provider", out var actual) && actual.ValueKind == JsonValueKind.String
            && actual.ValueEquals(provider) && args.TryGetProperty("op_name", out var op)
            && op.ValueKind == JsonValueKind.String && IsComputeOperation(op.GetString()!);
    }

    private static bool IsComputeOperation(string operation)
    {
        var separator = operation.IndexOf('_');
        if (separator > 0 && ulong.TryParse(operation.AsSpan(0, separator), out _))
        {
            operation = operation[(separator + 1)..];
        }
        return operation is "Conv" or "ConvTranspose" or "MatMul" or "Gemm" or "Attention" or "MultiHeadAttention" or
            "QLinearMatMul" or "QLinearConv" or "MatMulInteger" or "FusedMatMul" or "FusedConv" or "LSTM" or "GRU"
        || operation.StartsWith("CoreML", StringComparison.OrdinalIgnoreCase)
        || operation.StartsWith("OpenVINO", StringComparison.OrdinalIgnoreCase)
        || operation.StartsWith("VitisAI", StringComparison.OrdinalIgnoreCase)
        || operation.StartsWith("DmlFusedNode", StringComparison.OrdinalIgnoreCase)
        || operation.StartsWith("NvTensorRTRTX", StringComparison.OrdinalIgnoreCase);
    }

    private bool VerifyProfile()
    {
        if (profileDirectory is null)
        {
            return false;
        }
        try
        {
            var path = Session.EndProfiling();
            if (string.IsNullOrWhiteSpace(path) || Path.GetDirectoryName(path) != profileDirectory.FullName)
            {
                return false;
            }
            using var stream = File.OpenRead(path);
            using var trace = JsonDocument.Parse(stream);
            return HasComputeKernel(trace.RootElement, provider);
        }
        finally
        {
            DeleteProfile();
        }
    }

    private void DeleteProfile()
    {
        if (profileDirectory is not { } directory)
        {
            return;
        }
        try
        {
            directory.Delete(recursive: true);
            profileDirectory = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not delete ONNX execution profile: {0}", error.Message);
        }
    }
}
