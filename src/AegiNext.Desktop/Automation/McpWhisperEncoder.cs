using AegiNext.Inference;

namespace AegiNext.Desktop.Automation;

internal sealed record McpWhisperEncoder(string Executable, string Variant, BackendCapability Capability,
    Func<CancellationToken, Task<bool>> VerifyAssets)
{
    internal const string COREML = "coreml";
    internal const string OPENVINO = "openvino";
    internal const string VITISAI = "vitisai";

    internal string ComputeBackend => Variant == COREML ? COREML : $"npu-{Variant}";

    internal bool HasExecutionEvidence(string log, int inputCount)
    {
        var evidence = $"aeginext-whisper: encoded {Variant}";
        var completed = 0;
        foreach (var line in log.AsSpan().EnumerateLines())
        {
            if (line.SequenceEqual(evidence))
            {
                completed++;
            }
        }
        return completed == inputCount;
    }
}
