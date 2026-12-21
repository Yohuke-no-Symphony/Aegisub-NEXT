using AegiNext.Inference;

namespace AegiNext.Desktop.Automation;

internal sealed record McpWhisperExecution(string TranscriptPath, string ComputeBackend, string? ComputeFallbackReason = null,
    StageExecution? EncoderExecution = null);
