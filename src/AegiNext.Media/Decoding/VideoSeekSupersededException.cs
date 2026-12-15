namespace AegiNext.Media.Decoding;

internal sealed class VideoSeekSupersededException : OperationCanceledException
{
    internal VideoSeekSupersededException(bool requiresSeek = false) : base("The video location has been replaced by a new request.")
    {
        RequiresSeek = requiresSeek;
    }

    internal bool RequiresSeek { get; }
}
