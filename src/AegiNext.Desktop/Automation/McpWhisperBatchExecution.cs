using AegiNext.Inference;

namespace AegiNext.Desktop.Automation;

internal sealed record McpWhisperBatchExecution(IReadOnlyList<string> TranscriptPaths, string ComputeBackend,
    string? ComputeFallbackReason = null, StageExecution? EncoderExecution = null);
