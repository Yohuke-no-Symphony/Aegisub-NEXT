namespace AegiNext.Speech;

internal sealed class WhisperProgressReporter(IProgress<WhisperTransferProgress> progress, long offset, long total)
    : IProgress<WhisperTransferProgress>
{
    /// <inheritdoc />
    public void Report(WhisperTransferProgress value) =>
        progress.Report(new(offset + value.BytesTransferred, total, value.BytesPerSecond));
}
