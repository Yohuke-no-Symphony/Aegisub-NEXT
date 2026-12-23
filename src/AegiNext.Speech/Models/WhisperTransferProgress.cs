namespace AegiNext.Speech;

public readonly record struct WhisperTransferProgress(long BytesTransferred, long TotalBytes, double BytesPerSecond)
{
    public double Percent => TotalBytes > 0 ? BytesTransferred * 100d / TotalBytes : 0;
}
