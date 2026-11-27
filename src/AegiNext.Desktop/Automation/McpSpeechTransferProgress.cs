namespace AegiNext.Desktop.Automation;

internal readonly record struct McpSpeechTransferProgress(long BytesTransferred, long TotalBytes, double BytesPerSecond)
{
    internal double Percent => TotalBytes > 0 ? BytesTransferred * 100d / TotalBytes : 0;
}
