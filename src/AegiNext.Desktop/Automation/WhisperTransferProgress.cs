namespace AegiNext.Desktop.Automation;

internal sealed class WhisperTransferProgress(IProgress<McpSpeechTransferProgress> progress, long offset, long total)
    : IProgress<McpSpeechTransferProgress>
{
    /// <inheritdoc />
    public void Report(McpSpeechTransferProgress value) =>
        progress.Report(new(offset + value.BytesTransferred, total, value.BytesPerSecond));
}
